using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Kariera.Offers.Import;

/// <summary>A parsed e-mail: headers decoded, plain-text and HTML bodies decoded to strings (attachments ignored).</summary>
public sealed record MimeMessage(string Subject, string From, DateTimeOffset? Date, string PlainText, string Html);

/// <summary>
/// Small MIME reader for job-alert e-mails (<c>.eml</c> and <c>.mbox</c>): header unfolding, RFC 2047 words, multipart,
/// quoted-printable and base64. Not a general mail library and it never touches the network. Everything works on bytes
/// mapped 1:1 to chars (Latin-1), then bodies are decoded with their declared charset.
/// </summary>
public static partial class MimeParser
{
    private static readonly Encoding Latin1 = Encoding.Latin1;

    static MimeParser() { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); }

    public static MimeMessage ParseEml(string text) => ParseEml(Encoding.UTF8.GetBytes(text));

    public static MimeMessage ParseEml(byte[] bytes) => ParseEntity(Latin1.GetString(bytes));

    public static IReadOnlyList<MimeMessage> ParseMbox(string text) => ParseMbox(Encoding.UTF8.GetBytes(text));

    public static IReadOnlyList<MimeMessage> ParseMbox(byte[] bytes)
    {
        var raw = Latin1.GetString(bytes).Replace("\r\n", "\n");
        var messages = new List<MimeMessage>();
        var current = new StringBuilder();
        var inMessage = false;
        var prevBlank = true;
        foreach (var line in raw.Split('\n'))
        {
            // A new message starts with "From " at the start of the file or right after a blank line (mboxrd escapes body lines as ">From ").
            if (line.StartsWith("From ", StringComparison.Ordinal) && (!inMessage || prevBlank))
            {
                if (inMessage && current.Length > 0) messages.Add(ParseEntity(current.ToString()));
                current.Clear();
                inMessage = true;
                prevBlank = false;
                continue;
            }
            prevBlank = line.Length == 0;
            if (!inMessage) continue;
            current.Append(line.StartsWith(">From ", StringComparison.Ordinal) ? line[1..] : line).Append('\n');
        }
        if (inMessage && current.Length > 0) messages.Add(ParseEntity(current.ToString()));
        return messages;
    }

    private sealed record Entity(Dictionary<string, string> Headers, string Body);

    private static MimeMessage ParseEntity(string raw)
    {
        var entity = Split(raw);
        var plain = new StringBuilder();
        var html = new StringBuilder();
        Collect(entity, plain, html);
        DateTimeOffset.TryParse(entity.Headers.GetValueOrDefault("date"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date);
        return new(DecodeWords(entity.Headers.GetValueOrDefault("subject", "")), DecodeWords(entity.Headers.GetValueOrDefault("from", "")),
            date == default ? null : date, plain.ToString().Trim(), html.ToString().Trim());
    }

    private static void Collect(Entity e, StringBuilder plain, StringBuilder html)
    {
        var (type, parms) = ContentType(e.Headers.GetValueOrDefault("content-type", "text/plain"));
        if (e.Headers.GetValueOrDefault("content-disposition", "").StartsWith("attachment", StringComparison.OrdinalIgnoreCase)) return;
        if (type.StartsWith("multipart/", StringComparison.Ordinal) && parms.TryGetValue("boundary", out var boundary))
        {
            foreach (var part in SplitParts(e.Body, boundary)) Collect(Split(part), plain, html);
            return;
        }
        if (type is not ("text/plain" or "text/html")) return;
        var text = DecodeBody(e.Body, e.Headers.GetValueOrDefault("content-transfer-encoding", "7bit"), parms.GetValueOrDefault("charset", "utf-8"));
        (type == "text/html" ? html : plain).Append(text).Append('\n');
    }

    private static Entity Split(string raw)
    {
        raw = raw.Replace("\r\n", "\n");
        var idx = raw.StartsWith('\n') ? 0 : raw.IndexOf("\n\n", StringComparison.Ordinal);
        var head = idx < 0 ? raw : raw[..idx];
        var body = idx < 0 ? "" : raw[(idx + 2)..];
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? key = null;
        foreach (var line in head.Split('\n'))
        {
            if (line.Length == 0) continue;
            if ((line[0] == ' ' || line[0] == '\t') && key is not null) { headers[key] += " " + line.Trim(); continue; }
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            key = line[..colon].Trim().ToLowerInvariant();
            headers[key] = line[(colon + 1)..].Trim();
        }
        return new(headers, body);
    }

    private static IEnumerable<string> SplitParts(string body, string boundary)
    {
        var parts = body.Split("--" + boundary);
        for (var i = 1; i < parts.Length; i++)
        {
            var p = parts[i];
            if (p.StartsWith("--", StringComparison.Ordinal)) yield break; // closing delimiter
            yield return p.TrimStart('\r', '\n');
        }
    }

    private static (string Type, Dictionary<string, string> Params) ContentType(string value)
    {
        var pieces = value.Split(';');
        var parms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var piece in pieces.Skip(1))
        {
            var eq = piece.IndexOf('=');
            if (eq > 0) parms[piece[..eq].Trim()] = piece[(eq + 1)..].Trim().Trim('"');
        }
        return (pieces[0].Trim().ToLowerInvariant(), parms);
    }

    private static string DecodeBody(string body, string encoding, string charset)
    {
        byte[] bytes;
        switch (encoding.Trim().ToLowerInvariant())
        {
            case "base64":
                try { bytes = Convert.FromBase64String(Regex.Replace(body, @"\s+", "")); }
                catch (FormatException) { bytes = Latin1.GetBytes(body); }
                break;
            case "quoted-printable":
                bytes = QuotedPrintable(body);
                break;
            default:
                bytes = Latin1.GetBytes(body);
                break;
        }
        return GetEncoding(charset).GetString(bytes);
    }

    private static byte[] QuotedPrintable(string text)
    {
        var bytes = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '=' && i + 1 < text.Length && text[i + 1] == '\n') { i++; continue; }
            if (c == '=' && i + 2 < text.Length && Uri.IsHexDigit(text[i + 1]) && Uri.IsHexDigit(text[i + 2]))
            {
                bytes.Add(Convert.ToByte(text.Substring(i + 1, 2), 16));
                i += 2;
                continue;
            }
            bytes.Add((byte)c);
        }
        return [.. bytes];
    }

    private static Encoding GetEncoding(string charset)
    {
        try { return Encoding.GetEncoding(charset.Trim()); }
        catch (ArgumentException) { return Encoding.UTF8; }
    }

    /// <summary>Decodes RFC 2047 encoded words (<c>=?utf-8?B?...?=</c>) in a header value.</summary>
    public static string DecodeWords(string value)
    {
        var joined = Regex.Replace(value, @"\?=\s+=\?", "?==?"); // adjacent encoded words join without the space
        return EncodedWord().Replace(joined, m =>
        {
            var enc = GetEncoding(m.Groups["cs"].Value);
            var data = m.Groups["text"].Value;
            if (string.Equals(m.Groups["e"].Value, "B", StringComparison.OrdinalIgnoreCase))
            {
                try { return enc.GetString(Convert.FromBase64String(data)); } catch (FormatException) { return m.Value; }
            }
            return enc.GetString(QuotedPrintable(data.Replace('_', ' ')));
        });
    }

    /// <summary>Strips tags from HTML and decodes entities; block-level tags become line breaks.</summary>
    public static string HtmlToText(string html)
    {
        var t = Regex.Replace(html, @"<(script|style)\b.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"<\s*(br|/p|/div|/tr|/li|/h\d|/table)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"<[^>]+>", " ");
        t = WebUtility.HtmlDecode(t);
        t = Regex.Replace(t, @"[ \t ]+", " ");
        t = Regex.Replace(t, @" ?\n ?", "\n");
        return Regex.Replace(t, @"\n{3,}", "\n\n").Trim();
    }

    [GeneratedRegex(@"=\?(?<cs>[^?]+)\?(?<e>[BbQq])\?(?<text>[^?]*)\?=")]
    private static partial Regex EncodedWord();
}
