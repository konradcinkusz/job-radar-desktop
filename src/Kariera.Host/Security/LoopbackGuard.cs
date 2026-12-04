using System.Net;

namespace Kariera.Host.Security;

/// <summary>The host listens on loopback only. <see cref="Validate"/> refuses any configured address that is not 127.0.0.0/8, ::1 or localhost; the request guard repeats the check on the remote address and on the Host header (DNS rebinding).</summary>
public static class LoopbackGuard
{
    public const string DefaultUrl = "http://127.0.0.1:0";

    public static void Validate(IEnumerable<string> urls)
    {
        foreach (var url in urls)
        {
            var wildcard = url.Contains("://+") || url.Contains("://*");
            if (wildcard || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsLoopbackHost(uri.Host))
                throw new InvalidOperationException($"Kariera.Host may listen on loopback only, not on '{url}'.");
        }
    }

    public static bool IsLoopbackHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        var bare = host.Trim('[', ']');
        return IPAddress.TryParse(bare, out var ip) && IPAddress.IsLoopback(ip);
    }

    /// <summary>A null address happens only on the in-memory test server; Kestrel always sets it.</summary>
    public static bool IsLoopbackAddress(IPAddress? address) => address is null || IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
}
