using System.Text.Json;

namespace Kariera.Shell.Logic;

/// <summary>User-level shell options. Stored as a small JSON file; a missing or damaged file means defaults.</summary>
public sealed record ShellSettings(bool CloseToTray = false)
{
    public static ShellSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new ShellSettings();
        try { return JsonSerializer.Deserialize<ShellSettings>(json, JsonSerializerOptions.Web) ?? new ShellSettings(); }
        catch (JsonException) { return new ShellSettings(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);
}
