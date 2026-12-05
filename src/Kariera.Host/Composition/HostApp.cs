using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Core.Abstractions;
using Kariera.Host.Diagnostics;
using Kariera.Host.Endpoints;
using Kariera.Host.Security;
using Kariera.Host.Services;
using Microsoft.AspNetCore.Diagnostics;

namespace Kariera.Host.Composition;

/// <summary>Builds the host. The shell (or <c>Program.cs</c>) passes the composition that registers the services; <see cref="RealServices.AddKarieraServices"/> binds the real modules (or the stubs in Demo mode).
/// Configuration: <c>Kariera:AccessToken</c> (per-run token, generated when absent), <c>urls</c> (loopback only, default <see cref="LoopbackGuard.DefaultUrl"/>).</summary>
public static class HostApp
{
    public const string TokenSetting = "Kariera:AccessToken";

    public static WebApplication Create(string[] args, Action<IServiceCollection> composition) => Create(args, (services, _) => composition(services));

    /// <summary>The composition receives the configuration too, so it can pick the mode (<c>Kariera:Mode</c>) and the gateway address.</summary>
    public static WebApplication Create(string[] args, Action<IServiceCollection, IConfiguration> composition)
    {
        var builder = WebApplication.CreateBuilder(args);
        if (string.IsNullOrEmpty(builder.Configuration["urls"])) builder.WebHost.UseUrls(LoopbackGuard.DefaultUrl);

        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        // Resolved lazily so a test or the shell can supply the token through configuration.
        builder.Services.AddSingleton(sp => new HostAccess(sp.GetRequiredService<IConfiguration>()[TokenSetting] is { Length: > 0 } t ? t : HostAccess.Generate()));
        builder.Services.AddSingleton<OnboardingService>();
        builder.Services.AddKarieraUpdates(builder.Configuration);
        composition(builder.Services, builder.Configuration);
        builder.Services.AddKarieraDiagnostics(builder.Configuration);

        var app = builder.Build();
        LoopbackGuard.Validate((app.Configuration["urls"] ?? LoopbackGuard.DefaultUrl).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        app.UseExceptionHandler(errors => errors.Run(HandleError));
        app.UseKarieraSecurity();
        app.UseKarieraDiagnostics();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapDiagnosticsEndpoints();
        app.MapKarieraApi();
        return app;
    }

    private static async Task HandleError(HttpContext ctx)
    {
        var error = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
        var (status, body) = error switch
        {
            null => (500, new ApiError(ErrorCodes.Internal)),
            ApiException api => (api.Status, new ApiError(api.Code, api.Detail)),
            _ when Real.GatewayErrorMapping.Map(error!) is { } mapped => (mapped.Status, new ApiError(mapped.Code, mapped.Detail)),
            _ => (500, new ApiError(ErrorCodes.Internal)),
        };
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        ctx.Response.Headers.CacheControl = "no-store";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), ctx.RequestAborted);
    }
}
