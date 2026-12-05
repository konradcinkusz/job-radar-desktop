using Kariera.Host.Services;

namespace Kariera.Host.Endpoints;

internal static class ContactEndpoints
{
    public static void MapContactEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/profile/contact", (IContactService s, CancellationToken ct) => s.GetAsync(ct));
        api.MapPut("/profile/contact", (ContactProfile p, IContactService s, CancellationToken ct) => s.SaveAsync(p, ct));
        api.MapPost("/profile/contact/skip", (IContactService s, CancellationToken ct) => s.SkipAsync(ct));
    }
}
