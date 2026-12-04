using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Core.Abstractions;
using Kariera.Host.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Kariera.Host.Tests;

/// <summary>A host in Demo mode (the stub services) with a known token and a fixed clock. A new instance per test: the stubs keep state.</summary>
public sealed class TestHost : WebApplicationFactory<Program>
{
    public const string Token = "test-token-0123456789abcdef";
    public static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("Kariera:AccessToken", Token);
        builder.UseSetting("Kariera:Mode", "Demo");
        builder.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(Now)));
    }

    /// <summary>A client that sends the token header.</summary>
    public HttpClient Api()
    {
        var c = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Add(HostAccess.HeaderName, Token);
        return c;
    }

    /// <summary>A client with a licence key and AI consent already given, for the endpoints that call a model.</summary>
    public async Task<HttpClient> ReadyApiAsync()
    {
        var c = Api();
        (await c.PostAsJsonAsync("/api/license/activate", new { key = "KARIERA-DEMO-test1" })).EnsureSuccessStatusCode();
        (await c.PutAsJsonAsync("/api/consent", new { aiProcessing = true })).EnsureSuccessStatusCode();
        return c;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock { public DateTimeOffset UtcNow => now; }
}

public static class HttpExtensions
{
    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task<JsonElement> OkJsonAsync(this HttpResponseMessage r)
    {
        if (r.StatusCode != HttpStatusCode.OK) throw new Xunit.Sdk.XunitException($"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.ReadJsonAsync();
    }
}
