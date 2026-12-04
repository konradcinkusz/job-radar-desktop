using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Kariera.Offers.Search;

/// <summary>A node of the tolerant HTML tree used by the portal adapters. Malformed markup never throws; unknown closing tags are ignored.</summary>
internal sealed class HtmlNode
{
    public string Tag { get; init; } = "";
    public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<HtmlNode> Children { get; } = [];
    public string? TextContent { get; init; }
    public HtmlNode? Parent { get; set; }

    public string? Attr(string name) => Attributes.TryGetValue(name, out var v) ? v : null;
    public bool IsText => TextContent is not null;

    public IEnumerable<HtmlNode> Descendants()
    {
        foreach (var c in Children)
        {
            if (!c.IsText) yield return c;
            foreach (var d in c.Descendants()) yield return d;
        }
    }

    /// <summary>Visible text with whitespace collapsed.</summary>
    public string InnerText()
    {
        var sb = new StringBuilder();
        void Walk(HtmlNode n)
        {
            foreach (var c in n.Children)
            {
                if (c.IsText) sb.Append(c.TextContent).Append(' ');
                else if (c.Tag is not ("script" or "style")) Walk(c);
            }
        }
        Walk(this);
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public IEnumerable<HtmlNode> Select(string selector) => HtmlSelector.Select(this, selector);
    public HtmlNode? SelectFirst(string selector) => Select(selector).FirstOrDefault();
}

internal static class HtmlParser
{
    private static readonly HashSet<string> Void = ["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"];
    private static readonly Regex TagRx = new(@"<!--.*?-->|<(/?)([a-zA-Z][a-zA-Z0-9:-]*)((?:[^>""']|""[^""]*""|'[^']*')*)>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex AttrRx = new(@"([^\s=/""'<>]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+)))?", RegexOptions.Compiled);
    private const int MaxDepth = 256;

    public static HtmlNode Parse(string html)
    {
        var root = new HtmlNode { Tag = "#root" };
        var stack = new List<HtmlNode> { root };
        var pos = 0;
        foreach (Match m in TagRx.Matches(html ?? ""))
        {
            if (m.Index < pos) continue; // inside a raw script/style block already consumed
            if (m.Index > pos) AddText(stack[^1], html!.Substring(pos, m.Index - pos));
            pos = m.Index + m.Length;
            if (m.Value.StartsWith("<!--", StringComparison.Ordinal)) continue;
            var closing = m.Groups[1].Value == "/";
            var tag = m.Groups[2].Value.ToLowerInvariant();
            if (closing)
            {
                var idx = stack.FindLastIndex(n => n.Tag == tag);
                if (idx > 0) stack.RemoveRange(idx, stack.Count - idx);
                continue;
            }
            var node = new HtmlNode { Tag = tag, Parent = stack[^1] };
            foreach (Match a in AttrRx.Matches(m.Groups[3].Value))
            {
                var val = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value;
                node.Attributes[a.Groups[1].Value] = WebUtility.HtmlDecode(val);
            }
            stack[^1].Children.Add(node);
            var selfClosed = m.Value.EndsWith("/>", StringComparison.Ordinal);
            if (Void.Contains(tag) || selfClosed) continue;
            if (tag is "script" or "style")
            {
                var end = html!.IndexOf("</" + tag, pos, StringComparison.OrdinalIgnoreCase);
                var stop = end < 0 ? html.Length : end;
                if (stop > pos) node.Children.Add(new HtmlNode { TextContent = html.Substring(pos, stop - pos), Parent = node });
                var close = end < 0 ? -1 : html.IndexOf('>', end);
                pos = close < 0 ? html.Length : close + 1;
                continue;
            }
            if (stack.Count < MaxDepth) stack.Add(node);
        }
        if (pos < (html?.Length ?? 0)) AddText(stack[^1], html!.Substring(pos));
        return root;
    }

    private static void AddText(HtmlNode parent, string raw)
    {
        var t = WebUtility.HtmlDecode(raw);
        if (t.Trim().Length > 0) parent.Children.Add(new HtmlNode { TextContent = t, Parent = parent });
    }
}

/// <summary>Tiny selector language: space-separated compound selectors (descendant), each <c>tag</c>, <c>.class</c>, <c>[attr]</c>, <c>[attr=value]</c>, <c>[attr*=value]</c> in any combination.</summary>
internal static class HtmlSelector
{
    private sealed record Part(string? Tag, List<string> Classes, List<(string Name, string Op, string? Value)> Attrs);

    private static readonly Regex Token = new(@"^[a-zA-Z][a-zA-Z0-9-]*|\.[\w-]+|\[([\w:-]+)(?:(\*?=)(?:""([^""]*)""|'([^']*)'|([^\]]*)))?\]", RegexOptions.Compiled);

    public static IEnumerable<HtmlNode> Select(HtmlNode scope, string selector)
    {
        var parts = selector.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ParsePart).ToList();
        if (parts.Count == 0) return [];
        IEnumerable<HtmlNode> current = [scope];
        foreach (var part in parts)
            current = current.SelectMany(n => n.Descendants().Where(d => Matches(d, part))).Distinct();
        return current;
    }

    private static Part ParsePart(string s)
    {
        string? tag = null; var classes = new List<string>(); var attrs = new List<(string, string, string?)>();
        var rest = s;
        while (rest.Length > 0)
        {
            var m = Token.Match(rest);
            if (!m.Success || m.Length == 0) break;
            var v = m.Value;
            if (v[0] == '.') classes.Add(v[1..]);
            else if (v[0] == '[') attrs.Add((m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : "", m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Success ? m.Groups[4].Value : m.Groups[5].Success ? m.Groups[5].Value : null));
            else tag = v.ToLowerInvariant();
            rest = rest[m.Length..];
        }
        return new Part(tag, classes, attrs);
    }

    private static bool Matches(HtmlNode n, Part p)
    {
        if (p.Tag is not null && n.Tag != p.Tag) return false;
        if (p.Classes.Count > 0)
        {
            var have = (n.Attr("class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!p.Classes.All(c => have.Contains(c, StringComparer.Ordinal))) return false;
        }
        foreach (var (name, op, value) in p.Attrs)
        {
            var a = n.Attr(name);
            if (a is null) return false;
            if (op == "=" && a != value) return false;
            if (op == "*=" && (value is null || !a.Contains(value, StringComparison.Ordinal))) return false;
        }
        return true;
    }
}
