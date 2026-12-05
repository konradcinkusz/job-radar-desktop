using System.Text.Json;
using Kariera.Host.Services;

namespace Kariera.Host.Security;

/// <summary>Request pipeline guards, in order: security headers, loopback guard, access token (header or cookie), CSRF header for cookie-authenticated writes.</summary>
public static class SecurityMiddleware
{
    /// <summary>No inline script or style and no external origin: the UI may talk to its own host only.</summary>
    public const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; " +
        "base-uri 'none'; form-action 'self'; frame-ancestors 'none'; object-src 'none'";

    public static IApplicationBuilder UseKarieraSecurity(this IApplicationBuilder app)
    {
        app.Use(async (ctx, next) =>
        {
            var h = ctx.Response.Headers;
            h["Content-Security-Policy"] = ContentSecurityPolicy;
            h["X-Content-Type-Options"] = "nosniff";
            h["Referrer-Policy"] = "no-referrer";
            h["X-Frame-Options"] = "DENY";
            h["Cross-Origin-Resource-Policy"] = "same-origin";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            if (ctx.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
            await next();
        });

        app.Use(async (ctx, next) =>
        {
            if (!LoopbackGuard.IsLoopbackAddress(ctx.Connection.RemoteIpAddress)) { await Reject(ctx, 403, ErrorCodes.NotLoopback); return; }
            if (!LoopbackGuard.IsLoopbackHost(ctx.Request.Host.Host)) { await Reject(ctx, 421, ErrorCodes.BadHost); return; }
            await next();
        });

        app.Use(async (ctx, next) =>
        {
            var access = ctx.RequestServices.GetRequiredService<HostAccess>();
            if (access.Matches(ctx.Request.Headers[HostAccess.HeaderName].ToString())) { await next(); return; }

            if (access.Matches(ctx.Request.Cookies[HostAccess.CookieName]))
            {
                var safe = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method);
                if (!safe && !ctx.Request.Headers.ContainsKey(HostAccess.RequestHeaderName)) { await Reject(ctx, 403, ErrorCodes.Csrf); return; }
                await next();
                return;
            }

            // The shell opens "/?token=…" once; the cookie replaces it and the token disappears from the address bar.
            if (ctx.Request.Path == "/" && HttpMethods.IsGet(ctx.Request.Method) && access.Matches(ctx.Request.Query[HostAccess.QueryName].ToString()))
            {
                ctx.Response.Cookies.Append(HostAccess.CookieName, access.Token, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true });
                ctx.Response.Redirect("/");
                return;
            }

            await Reject(ctx, 401, ErrorCodes.TokenRequired);
        });
        return app;
    }

    private static Task Reject(HttpContext ctx, int status, string code)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(new ApiError(code), JsonSerializerOptions.Web), ctx.RequestAborted);
    }
}
