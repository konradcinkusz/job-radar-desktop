using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Kariera.Contracts;
using Kariera.Core.Abstractions;

namespace Kariera.Gateway.Client;

/// <summary>
/// The application's only way to a model. Order of every step: consent gate (no consent: <see cref="ConsentRequiredException"/>, zero network calls) →
/// catalogue lookup → licence token → pseudonymise System and Messages with one mapping → size check against <see cref="StepDefinition.MaxInputChars"/>
/// → POST with Bearer token and a stable request id → retry 5xx/network with backoff (4xx never, rate_limited honours Retry-After) →
/// map <see cref="ProxyError"/> to typed exceptions → report credits → restore placeholders in the reply.
/// Nothing sent or received is logged, and the mapping is dropped when the call ends.
/// Licence and portal-config calls carry no user content and need no consent.
/// </summary>
public sealed class HttpGatewayClient : IGatewayClient, IPortalConfigClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly GatewayOptions _options;
    private readonly ILicenseTokenProvider _tokens;
    private readonly IConsentProvider _consent;
    private readonly ICreditsSink _credits;
    private readonly IKnownEntitiesProvider _known;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public HttpGatewayClient(HttpClient http, GatewayOptions options, ILicenseTokenProvider tokens, IConsentProvider consent,
        ICreditsSink? credits = null, IKnownEntitiesProvider? known = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _options = options;
        _tokens = tokens;
        _consent = consent;
        _credits = credits ?? new NullCreditsSink();
        _known = known ?? new NoKnownEntities();
        _delay = delay ?? Task.Delay;
    }

    /// <summary>The balance from the latest successful response, or null before the first.</summary>
    public CreditsInfo? LastCredits { get; private set; }

    public async Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default)
    {
        if (!await _consent.HasConsentAsync(ct).ConfigureAwait(false)) throw new ConsentRequiredException();
        var step = StepCatalog.Find(request.StepId)
            ?? throw new GatewayException(GatewayErrorCodes.StepUnknown, "The step is not in the catalogue.");
        var token = await RequireTokenAsync(ct).ConfigureAwait(false);

        PseudonymSession session;
        StepRequest masked;
        try
        {
            var context = await _known.GetAsync(ct).ConfigureAwait(false);
            var texts = new List<string> { request.System };
            texts.AddRange(request.Messages.Select(m => m.Content));
            session = new Pseudonymizing(_options.PseudonymSeed).Begin(texts, context);
            masked = request with
            {
                System = session.Mask(request.System),
                Messages = [.. request.Messages.Select(m => m with { Content = session.Mask(m.Content) })],
                RequestId = request.RequestId ?? Guid.NewGuid().ToString("N"),
            };
        }
        catch (Exception e) when (e is not OperationCanceledException and not GatewayException)
        {
            // Fail closed: if masking cannot be done, nothing is sent. The inner exception may quote content, so it is not kept.
            throw new GatewayException(GatewayErrorCodes.PseudonymizationFailed, "The text could not be masked, so it was not sent.");
        }

        var size = masked.System.Length + masked.Messages.Sum(m => m.Content.Length);
        if (size > step.MaxInputChars)
            throw new InputTooLargeException($"The input has {size} characters; step '{step.Id}' allows {step.MaxInputChars}.");

        var body = JsonSerializer.SerializeToUtf8Bytes(masked, Json);
        using var response = await SendWithRetryAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, Url(Routes.Step)) { Content = new ByteArrayContent(body) };
            msg.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return msg;
        }, token, ct).ConfigureAwait(false);

        var reply = await ReadAsync<StepResponse>(response, ct).ConfigureAwait(false);
        Report(reply.Credits);
        return reply with { Text = session.Restore(reply.Text) };
    }

    public async Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default)
    {
        var token = await RequireTokenAsync(ct).ConfigureAwait(false);
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, Url(Routes.License)), token, ct).ConfigureAwait(false);
        var status = await ReadAsync<LicenseStatus>(response, ct).ConfigureAwait(false);
        Report(status.Credits);
        return status;
    }

    public async Task<string> GetPortalConfigAsync(CancellationToken ct = default)
    {
        var token = await RequireTokenAsync(ct).ConfigureAwait(false);
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, Url(Routes.PortalConfig)), token, ct).ConfigureAwait(false);
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private Uri Url(string route) => new(_options.BaseUrl, route.TrimStart('/'));

    private void Report(CreditsInfo credits)
    {
        LastCredits = credits;
        _credits.Report(credits);
    }

    private async Task<string> RequireTokenAsync(CancellationToken ct)
    {
        var token = await _tokens.GetTokenAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(token)
            ? throw new LicenseException(GatewayErrorCodes.LicenseInvalid, "No licence key is set.")
            : token;
    }

    // Returns a successful response, or throws a typed exception. Attempts: 1 + MaxRetries.
    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> build, string token, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var last = attempt >= _options.MaxRetries;
            HttpResponseMessage? response = null;
            try
            {
                using var msg = build();
                msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(_options.AttemptTimeout);
                response = await _http.SendAsync(msg, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                if (last) throw new GatewayOfflineException(e);
                await _delay(Backoff(attempt, null), ct).ConfigureAwait(false);
                continue;
            }

            if (response.IsSuccessStatusCode) return response;

            var status = (int)response.StatusCode;
            var retryAfter = RetryAfterOf(response);
            var retryable = status >= 500 || (status == 429 && (retryAfter ?? TimeSpan.Zero) <= _options.MaxRetryAfter);
            if (!retryable || last)
            {
                var error = await MapErrorAsync(response, retryAfter, ct).ConfigureAwait(false);
                response.Dispose();
                throw error;
            }
            response.Dispose();
            await _delay(Backoff(attempt, retryAfter), ct).ConfigureAwait(false);
        }
    }

    private TimeSpan Backoff(int attempt, TimeSpan? retryAfter)
    {
        var exp = TimeSpan.FromTicks(Math.Min(_options.MaxDelay.Ticks, _options.BaseDelay.Ticks << Math.Min(attempt, 20)));
        return retryAfter is { } r && r > exp ? r : exp;
    }

    private static TimeSpan? RetryAfterOf(HttpResponseMessage r)
    {
        var h = r.Headers.RetryAfter;
        if (h?.Delta is { } d) return d;
        if (h?.Date is { } at) return at > DateTimeOffset.UtcNow ? at - DateTimeOffset.UtcNow : TimeSpan.Zero;
        return null;
    }

    private static async Task<GatewayException> MapErrorAsync(HttpResponseMessage r, TimeSpan? retryAfter, CancellationToken ct)
    {
        var status = (int)r.StatusCode;
        ProxyError? error = null;
        try { error = await r.Content.ReadFromJsonAsync<ProxyError>(Json, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { }

        var code = !string.IsNullOrWhiteSpace(error?.Code) ? error!.Code : status switch
        {
            401 => GatewayErrorCodes.LicenseInvalid,
            402 => GatewayErrorCodes.CreditsExhausted,
            403 => GatewayErrorCodes.Blocked,
            413 => GatewayErrorCodes.InputTooLarge,
            429 => GatewayErrorCodes.RateLimited,
            >= 500 => GatewayErrorCodes.UpstreamError,
            _ => "http_" + status,
        };
        var message = string.IsNullOrWhiteSpace(error?.Message) ? $"The AI service answered {status} ({code})." : error!.Message;
        return code switch
        {
            GatewayErrorCodes.CreditsExhausted => new CreditsExhaustedException(message, status),
            GatewayErrorCodes.LicenseInvalid or GatewayErrorCodes.LicenseExpired => new LicenseException(code, message, status),
            GatewayErrorCodes.Blocked => new BlockedException(message, status),
            GatewayErrorCodes.InputTooLarge => new InputTooLargeException(message, status),
            GatewayErrorCodes.RateLimited => new RateLimitedException(message, retryAfter, status),
            _ => new GatewayException(code, message, status),
        };
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage r, CancellationToken ct)
    {
        try { return await r.Content.ReadFromJsonAsync<T>(Json, ct).ConfigureAwait(false) ?? throw new JsonException(); }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            throw new GatewayException(GatewayErrorCodes.BadResponse, "The AI service reply was not understood.", (int)r.StatusCode);
        }
    }
}
