using System.Reflection;
using Kariera.Contracts;
using Kariera.Proxy;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(sp => ProxyOptions.From(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SignedLicenseValidator>();
builder.Services.AddSingleton<MockLicenseValidator>();
// LICENSE_MODE=signed selects the signed validator; anything else goes to the mock validator, which accepts tokens only in mock mode (fail closed).
builder.Services.AddSingleton<ILicenseValidator>(sp => string.Equals(sp.GetRequiredService<ProxyOptions>().LicenseMode, "signed", StringComparison.OrdinalIgnoreCase)
    ? sp.GetRequiredService<SignedLicenseValidator>() : sp.GetRequiredService<MockLicenseValidator>());
builder.Services.AddSingleton<CreditStore>();
builder.Services.AddSingleton<RateLimiter>();
builder.Services.AddHttpClient<AnthropicClient>(c => c.Timeout = TimeSpan.FromSeconds(120));

var app = builder.Build();
var log = app.Logger;
if (string.Equals(app.Services.GetRequiredService<ProxyOptions>().LicenseMode, "signed", StringComparison.OrdinalIgnoreCase)
    && !app.Services.GetRequiredService<SignedLicenseValidator>().HasKey)
    log.LogError("LICENSE_MODE=signed but LICENSE_PUBLIC_KEY is missing or not a 32-byte base64 key: every licence will be refused");

static IResult Error(int status, string code, string message) => Results.Json(new ProxyError(code, message), statusCode: status);

static string? Token(HttpRequest r)
{
    var h = r.Headers.Authorization.ToString();
    if (h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return h[7..].Trim();
    var x = r.Headers["X-Kariera-License"].ToString();
    return x.Length > 0 ? x : null;
}

app.MapGet(Routes.Health, () => Results.Ok(new { status = "ok" }));

app.MapGet(Routes.License, (HttpRequest req, ILicenseValidator v, CreditStore credits, TimeProvider time) =>
{
    var id = v.Validate(Token(req));
    if (id is null) return Error(401, "license_invalid", "License is not valid.");
    if (id.Expires is { } exp && exp <= time.GetUtcNow()) return Error(401, "license_expired", "License has expired.");
    return Results.Ok(new LicenseStatus(id.LicenseId, true, id.Expires, credits.Get(id.LicenseId, id.IncludedGrosze)));
});

app.MapPost(Routes.Step, async (HttpRequest req, StepRequest? body, ILicenseValidator v, CreditStore credits,
    RateLimiter limiter, AnthropicClient upstream, ProxyOptions options, TimeProvider time, CancellationToken ct) =>
{
    var id = v.Validate(Token(req));
    if (id is null) return Error(401, "license_invalid", "License is not valid.");
    if (id.Expires is { } exp && exp <= time.GetUtcNow()) return Error(401, "license_expired", "License has expired.");
    if (body is null || body.Messages is null || body.Messages.Count == 0 || body.System is null
        || body.Messages.Any(m => m is null || m.Content is null || m.Role is not ("user" or "assistant")))
        return Error(400, "blocked", "Malformed step request.");
    var step = StepCatalog.Find(body.StepId ?? "");
    if (step is null) return Error(400, "step_unknown", "Unknown step.");
    var size = body.System.Length + body.Messages.Sum(m => m.Content.Length);
    if (size > step.MaxInputChars) return Error(413, "input_too_large", "Input exceeds the limit for this step.");
    if (!limiter.TryAcquire(id.LicenseId)) return Error(429, "rate_limited", "Too many requests.");
    if (credits.Get(id.LicenseId, id.IncludedGrosze).RemainingGrosze <= 0) return Error(402, "credits_exhausted", "No credits left.");

    var model = step.Tier == ModelTier.Strong ? options.ModelStrong : options.ModelCheap;
    UpstreamResult result;
    try { result = await upstream.CompleteAsync(model, step.MaxOutputTokens, body, ct); }
    catch (UpstreamException)
    {
        log.LogWarning("upstream_error licence={Licence} step={Step}", id.LicenseId, step.Id);
        return Error(502, "upstream_error", "The model provider failed.");
    }

    var micro = CostModel.MicroGrosze(options, model, result.Usage);
    var info = credits.Debit(id.LicenseId, micro, id.IncludedGrosze);
    log.LogInformation("step licence={Licence} step={Step} in={In} out={Out} cost_micro_grosze={Cost}",
        id.LicenseId, step.Id, result.Usage.InputTokens, result.Usage.OutputTokens, micro);
    return Results.Ok(new StepResponse(result.Text, result.Usage, info, model, result.RequestId));
});

app.MapGet(Routes.PortalConfig, async (ProxyOptions options) =>
{
    if (options.PortalConfigPath is { } p && File.Exists(p))
        return Results.File(await File.ReadAllBytesAsync(p), "application/json");
    await using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Kariera.Proxy.Resources.portal-config.default.json")!;
    using var ms = new MemoryStream();
    await s.CopyToAsync(ms);
    return Results.File(ms.ToArray(), "application/json");
});

// Detached minisign signature of the portal configuration, served as-is when the file exists.
app.MapGet(Routes.PortalConfig + ".sig", async (ProxyOptions options) =>
{
    var p = options.PortalConfigPath is { } c ? c + ".sig" : null;
    return p is not null && File.Exists(p) ? Results.File(await File.ReadAllBytesAsync(p), "text/plain") : Results.NotFound();
});

app.Run();

public partial class Program;
