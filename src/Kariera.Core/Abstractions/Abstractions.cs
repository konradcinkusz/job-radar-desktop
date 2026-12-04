using Kariera.Contracts;

namespace Kariera.Core.Abstractions;

public interface IClock { DateTimeOffset UtcNow { get; } }

public sealed class SystemClock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UtcNow; }

/// <summary>The only way the application reaches a model: through the proxy, one catalogue step at a time. Implemented by Kariera.Gateway.Client.</summary>
public interface IGatewayClient
{
    Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default);
    Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default);
}

/// <summary>Local, encrypted persistence. Collections are named buckets of JSON documents. Implemented by Kariera.Storage; <see cref="Kariera.Core.Testing.InMemoryStore"/> serves tests.</summary>
public interface IKarieraStore
{
    Task SaveAsync<T>(string collection, string id, T value, CancellationToken ct = default);
    Task<T?> GetAsync<T>(string collection, string id, CancellationToken ct = default);
    Task<IReadOnlyList<T>> ListAsync<T>(string collection, CancellationToken ct = default);
    Task DeleteAsync(string collection, string id, CancellationToken ct = default);
    /// <summary>Destroys everything, key included: afterwards the files on disk are unreadable.</summary>
    Task WipeAsync(CancellationToken ct = default);
}

/// <summary>Protects the data key at rest (Windows: DPAPI). Tests use a fixed key.</summary>
public interface IKeyProtector
{
    byte[] Protect(byte[] key);
    byte[] Unprotect(byte[] protectedKey);
}

/// <summary>Renders an HTML document to PDF. The app implements it with WebView2; tests use a fake.</summary>
public interface IPdfRenderer
{
    Task<byte[]> RenderAsync(string html, CancellationToken ct = default);
}

/// <summary>One page load by the local browser engine. <see cref="CaptchaDetected"/> and a 403/429 status make the search stop for that portal; they are never worked around.</summary>
public sealed record BrowserPage(Uri FinalUrl, int StatusCode, string Html, bool CaptchaDetected);

/// <summary>The local browser engine used for portal searches (Windows: WebView2 through the DevTools protocol, implemented in Kariera.Shell). Tests use a fake that serves saved HTML.</summary>
public interface IBrowserDriver
{
    Task<BrowserPage> NavigateAsync(Uri url, CancellationToken ct = default);
}
