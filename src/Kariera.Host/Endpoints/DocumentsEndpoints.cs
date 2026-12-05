using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class DocumentsEndpoints
{
    public static void MapDocumentsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/documents/templates", (IDocumentsService s, CancellationToken ct) => s.ListTemplatesAsync(ct));
        api.MapGet("/documents", (IDocumentsService s, CancellationToken ct) => s.ListAsync(ct));
        api.MapPost("/documents", (CreateDocumentRequest r, IDocumentsService s, CancellationToken ct) => s.CreateAsync(r, ct)).RequireAi();
        api.MapGet("/documents/{id}", (string id, IDocumentsService s, CancellationToken ct) => s.GetAsync(id, ct));
        api.MapPost("/documents/{id}/changes/{changeId}/approve", (string id, string changeId, IDocumentsService s, CancellationToken ct) => s.ApproveChangeAsync(id, changeId, ct));
        api.MapPost("/documents/{id}/changes/{changeId}/reject", (string id, string changeId, IDocumentsService s, CancellationToken ct) => s.RejectChangeAsync(id, changeId, ct));
        api.MapGet("/documents/{id}/download", async (string id, string? format, IDocumentsService s, CancellationToken ct) =>
        {
            if (!Enum.TryParse<DocumentFileFormat>(format, true, out var f)) throw ApiException.Invalid(ErrorCodes.UnknownFormat);
            return ApiEndpoints.File(await s.RenderAsync(id, f, ct));
        });
    }
}
