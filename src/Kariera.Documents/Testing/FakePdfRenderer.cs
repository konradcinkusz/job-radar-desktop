using System.Text;
using Kariera.Core.Abstractions;

namespace Kariera.Documents.Testing;

/// <summary>Test double for <see cref="IPdfRenderer"/>: returns a marker line plus the HTML bytes and records the HTML it was given.</summary>
public sealed class FakePdfRenderer : IPdfRenderer
{
    public const string Marker = "%PDF-FAKE\n";
    public List<string> Rendered { get; } = [];

    public Task<byte[]> RenderAsync(string html, CancellationToken ct = default)
    {
        Rendered.Add(html);
        return Task.FromResult(Encoding.UTF8.GetBytes(Marker + html));
    }
}
