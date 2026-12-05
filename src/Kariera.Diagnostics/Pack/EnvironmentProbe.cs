using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Kariera.Diagnostics.Pack;

/// <summary>Reads the versions of the machine's runtime: OS, .NET and the WebView2 runtime (Windows registry, read-only). No machine name, user name or path is read.</summary>
public static class EnvironmentProbe
{
    private const string WebView2ClientId = "{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";

    public static EnvironmentInfo Current(string appVersion) =>
        new(Clean(appVersion), Clean(RuntimeInformation.OSDescription), RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(), Clean(RuntimeInformation.FrameworkDescription), WebView2Version());

    /// <summary>Plain printable ASCII, no longer than a version line.</summary>
    public static string Clean(string? s)
    {
        var plain = new string((s ?? "").Where(c => c is >= ' ' and <= '~').ToArray()).Trim();
        var cut = plain.IndexOf('+'); // drop build metadata such as a commit id
        if (cut > 0) plain = plain[..cut];
        return plain.Length <= 96 ? plain : plain[..96];
    }

    public static string? WebView2Version()
    {
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var (hive, path) in new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\" + WebView2ClientId),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdate\Clients\" + WebView2ClientId),
            (Registry.CurrentUser, @"Software\Microsoft\EdgeUpdate\Clients\" + WebView2ClientId),
        })
        {
            try
            {
                using var key = hive.OpenSubKey(path);
                if (key?.GetValue("pv") is string v && v.Length > 0 && v.All(c => char.IsAsciiDigit(c) || c == '.')) return Clean(v);
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return null;
    }
}
