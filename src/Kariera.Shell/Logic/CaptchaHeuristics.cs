namespace Kariera.Shell.Logic;

/// <summary>
/// Simple, conservative detection of a bot-check page. A hit makes the search stop for that portal; the app never solves,
/// waits out or bypasses a challenge. False positives are acceptable, false negatives are not.
/// </summary>
public static class CaptchaHeuristics
{
    private static readonly string[] TitleMarkers =
    [
        "just a moment", "access denied", "attention required", "verify you are human", "are you a robot"
    ];

    private static readonly string[] DomMarkers =
    [
        "g-recaptcha", "recaptcha/api2/anchor", "h-captcha", "hcaptcha.com/1/api", "cf-challenge", "cf-turnstile",
        "challenges.cloudflare.com", "captcha-delivery.com", "/cdn-cgi/challenge-platform"
    ];

    public static bool Detect(string? title, string? html)
    {
        if (!string.IsNullOrEmpty(title))
            foreach (var m in TitleMarkers)
                if (title.Contains(m, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(html))
            foreach (var m in DomMarkers)
                if (html.Contains(m, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
