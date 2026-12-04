using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kariera.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kariera.Proxy.Tests;

public sealed class FakeUpstream : HttpMessageHandler
{
    public List<(Uri? Uri, string ApiKey, string Version, string Body)> Calls { get; } = [];
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public int InputTokens { get; set; } = 1000;
    public int OutputTokens { get; set; } = 500;
    public string Reply { get; set; } = "synthetic reply";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        Calls.Add((r.RequestUri, r.Headers.GetValues("x-api-key").Single(), r.Headers.GetValues("anthropic-version").Single(), await r.Content!.ReadAsStringAsync(ct)));
        if (Status != HttpStatusCode.OK) return new HttpResponseMessage(Status) { Content = new StringContent("{\"error\":\"boom\"}") };
        var json = JsonSerializer.Serialize(new { id = "msg_test", content = new[] { new { type = "text", text = Reply } }, usage = new { input_tokens = InputTokens, output_tokens = OutputTokens } });
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

public sealed class CapturingLogger : ILoggerProvider
{
    public List<string> Lines { get; } = [];
    public ILogger CreateLogger(string categoryName) => new L(this);
    public void Dispose() { }
    private sealed class L(CapturingLogger p) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        { lock (p.Lines) p.Lines.Add(formatter(state, exception) + exception); }
    }
}

public sealed class ProxyApp : IDisposable
{
    public const string Token = "KARIERA-DEMO-test1";
    public FakeUpstream Upstream { get; } = new();
    public CapturingLogger Logs { get; } = new();
    public string Dir { get; } = Directory.CreateTempSubdirectory().FullName;
    public WebApplicationFactory<Program> Factory { get; }

    public ProxyApp(Dictionary<string, string?>? settings = null)
    {
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(Merge(new Dictionary<string, string?>
            {
                ["DB_PATH"] = Path.Combine(Dir, "k.db"),
                ["ANTHROPIC_API_KEY"] = "test-key-not-real",
                ["ANTHROPIC_BASE_URL"] = "https://upstream.test",
                ["LICENSE_MODE"] = "mock",
            }, settings)));
            b.ConfigureServices(s => s.AddHttpClient<AnthropicClient>().ConfigurePrimaryHttpMessageHandler(() => Upstream));
            b.ConfigureLogging(l => l.AddProvider(Logs));
        });
    }

    private static Dictionary<string, string?> Merge(Dictionary<string, string?> a, Dictionary<string, string?>? b)
    {
        foreach (var kv in b ?? []) a[kv.Key] = kv.Value;
        return a;
    }

    public HttpClient Client(string? token = Token)
    {
        var c = Factory.CreateClient();
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    public static StepRequest Req(string step = StepIds.ScoreOffer, string text = "hello") =>
        new(step, "sys", [new ChatMessage("user", text)]);

    public Task<HttpResponseMessage> Step(StepRequest r, string? token = Token) => Client(token).PostAsJsonAsync(Routes.Step, r);

    public void Dispose() { Factory.Dispose(); try { Directory.Delete(Dir, true); } catch (IOException) { } }
}

public static class Ext
{
    public static async Task<ProxyError?> Err(this HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<ProxyError>();
}
