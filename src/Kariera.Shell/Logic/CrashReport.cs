using System.Diagnostics;
using System.Text;

namespace Kariera.Shell.Logic;

/// <summary>
/// Builds the text of a crash log. Privacy rule: it contains exception type names and method names only. Exception messages,
/// data and inner values are never included, because they can carry what the user typed or the content of a document.
/// </summary>
public static class CrashReport
{
    public static string Format(Exception ex, DateTimeOffset when, string appVersion)
    {
        var sb = new StringBuilder();
        sb.Append("Kariera ").Append(appVersion).Append(" crash ").AppendLine(when.ToString("u"));
        var depth = 0;
        for (var e = ex; e is not null && depth < 8; e = e.InnerException, depth++)
        {
            sb.Append(depth == 0 ? "exception: " : "inner: ").AppendLine(e.GetType().FullName);
            foreach (var f in new StackTrace(e).GetFrames())
            {
                var m = f.GetMethod();
                if (m is null) continue;
                sb.Append("  at ").Append(m.DeclaringType?.FullName).Append('.').AppendLine(m.Name);
            }
        }
        return sb.ToString();
    }
}
