using System.Text;

namespace Kariera.Documents;

internal static class Html
{
    /// <summary>Escapes markup characters only; letters such as Polish diacritics stay as they are.</summary>
    public static string Esc(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var c in s)
            sb.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\'' => "&#39;", _ => c.ToString() });
        return sb.ToString();
    }
}
