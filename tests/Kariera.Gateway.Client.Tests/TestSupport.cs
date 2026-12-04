using System.Net;
using System.Text;
using System.Text.Json;
using Kariera.Contracts;
using Kariera.Pseudonymization;

namespace Kariera.Gateway.Client.Tests;

/// <summary>Synthetic data only: an invented person with checksum-valid identifiers that belong to nobody.</summary>
internal static class Synthetic
{
    public const string Pesel = "44051401359";
    public const string Nip = "123-456-32-18";
    public const string Email = "zofia.testowa@example.com";
    public const string Phone = "+48 600 100 200";
    public const string Address = "ul. Probna 7/3, 00-001 Przykladowo";
    public const string Person = "Zofia Testowa";

    public static string Text =>
        $"CV of {Person}, PESEL {Pesel}, NIP {Nip}, mail {Email}, tel. {Phone}, living at {Address}. Looking for a job.";

    public static PseudonymContext Context => new(
        [new PersonEntity("Zofia", "Testowa", Gender.Female)],
        [new KnownEntity(IdentifierKind.Address, Address)]);

    public static readonly string[] Secrets = [Pesel, Nip, "123-456-32-18", Email, Phone, "Probna", "Testowa", "Zofia"];
}

internal sealed class FakeHandler(Func<HttpRequestMessage, string?, int, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string? Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Calls.Add((request, body));
        return respond(request, body, Calls.Count);
    }
}

internal static class Replies
{
    public static HttpResponseMessage Json(HttpStatusCode code, object value) =>
        new(code) { Content = new StringContent(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Error(HttpStatusCode code, string errorCode) => Json(code, new ProxyError(errorCode, "synthetic " + errorCode));

    public static HttpResponseMessage Ok(string text, CreditsInfo? credits = null) =>
        Json(HttpStatusCode.OK, new StepResponse(text, new TokenUsage(5, 5), credits ?? new CreditsInfo(4_000, 5_000, 1_000), "m", "r"));
}

internal sealed class Tokens(string? token = "KARIERA-DEMO-test") : ILicenseTokenProvider
{
    public Task<string?> GetTokenAsync(CancellationToken ct = default) => Task.FromResult(token);
}

internal sealed class Consent(bool given) : IConsentProvider
{
    public Task<bool> HasConsentAsync(CancellationToken ct = default) => Task.FromResult(given);
}

internal sealed class CreditsRecorder : ICreditsSink
{
    public List<CreditsInfo> Seen { get; } = [];
    public void Report(CreditsInfo credits) => Seen.Add(credits);
}

internal sealed class FixedEntities(PseudonymContext c) : IKnownEntitiesProvider
{
    public Task<PseudonymContext> GetAsync(CancellationToken ct = default) => Task.FromResult(c);
}

internal static class Make
{
    public static (HttpGatewayClient Client, FakeHandler Handler, List<TimeSpan> Delays, CreditsRecorder Credits) Client(
        Func<HttpRequestMessage, string?, int, HttpResponseMessage> respond, bool consent = true, string? token = "KARIERA-DEMO-test",
        PseudonymContext? context = null, Action<GatewayOptions>? configure = null)
    {
        var handler = new FakeHandler(respond);
        var options = new GatewayOptions { BaseUrl = new Uri("https://proxy.invalid/"), PseudonymSeed = 7, MaxRetries = 3 };
        configure?.Invoke(options);
        var delays = new List<TimeSpan>();
        var credits = new CreditsRecorder();
        var client = new HttpGatewayClient(new HttpClient(handler), options, new Tokens(token), new Consent(consent), credits,
            new FixedEntities(context ?? Synthetic.Context), (d, _) => { delays.Add(d); return Task.CompletedTask; });
        return (client, handler, delays, credits);
    }

    public static StepRequest Step(string text, string id = StepIds.ExtractFacts) =>
        new(id, "You extract facts.", [new ChatMessage("user", text)]);
}
