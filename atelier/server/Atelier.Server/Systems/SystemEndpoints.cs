using System.Text;
using Atelier.Server.Books;
using Atelier.Server.Campaigns;
using Atelier.Server.Data;
using MongoDB.Driver;
using Viginti.Rules;

namespace Atelier.Server.Systems;

/// <param name="Campaigns">How many campaigns use it.</param>
public sealed record SystemSummary(string Id, LocalText Name, int Version, bool BuiltIn, bool Replaces, int Campaigns);

public static class SystemEndpoints
{
    public static void MapSystems(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/api/systems");

        group.MapGet("/", async (SystemCatalog catalog, AtelierDatabase database, CancellationToken cancellation) =>
        {
            List<Campaign> campaigns = await database.Campaigns.ListAsync(Builders<Campaign>.Filter.Empty, cancellation);
            return (await catalog.ListAsync(cancellation)).Select(installed => new SystemSummary(
                installed.Pack.Id, installed.Pack.Name, installed.Pack.Version, installed.BuiltIn, installed.Replaces,
                campaigns.Count(campaign => campaign.Game == installed.Pack.Id)));
        });

        // The pack is the raw body.
        group.MapPost("/", async (HttpRequest request, SystemCatalog catalog, CancellationToken cancellation) =>
        {
            try
            {
                SystemPack pack = PackFile.Read(await ReadAsync(request, cancellation));
                if (pack.Id == Campaign.OtherGame)
                    return Results.BadRequest(Texts.Say($"L’identifiant « {pack.Id} » est réservé."));
                if (await catalog.FindAsync(pack.Id, cancellation) is { } known && known.Version > pack.Version)
                    return Results.BadRequest(Texts.Say($"Cet atelier a déjà la version {known.Version} de ce pack, plus récente que la version {pack.Version}."));
                await catalog.ImportAsync(pack, cancellation);
                return Results.Ok(new { pack.Id, pack.Name, pack.Version });
            }
            catch (PackException refusal)
            {
                return Results.BadRequest(refusal.Message);
            }
        });

        // To write another one from it.
        group.MapGet("/{id}/file", async (string id, SystemCatalog catalog, CancellationToken cancellation) =>
            await catalog.FindAsync(id, cancellation) is { } pack
                ? Results.File(Encoding.UTF8.GetBytes(PackFile.WriteForPeople(pack)), "application/json", $"{pack.Id}-{pack.Version}.json")
                : Results.NotFound());

        group.MapDelete("/{id}", async (string id, SystemCatalog catalog, AtelierDatabase database, CancellationToken cancellation) =>
        {
            InstalledPack? installed = (await catalog.ListAsync(cancellation)).Find(installed => installed.Pack.Id == id);
            if (installed is null or { BuiltIn: true })
                return Results.NotFound();
            List<Campaign> users = await database.Campaigns.ListAsync(Builders<Campaign>.Filter.Eq(campaign => campaign.Game, id), cancellation);
            if (users.Count > 0 && !installed.Replaces)
                return Results.BadRequest(Texts.Say($"La campagne « {users[0].Name} » utilise ce pack."));
            if (!installed.Replaces && await database.Books.CountAsync(Builders<Book>.Filter.Eq(book => book.Game, id), cancellation) > 0)
                return Results.BadRequest(Texts.Say($"Des livres sont rangés sous ce jeu. Retire-les d’abord."));
            await catalog.RemoveAsync(id, cancellation);
            return Results.NoContent();
        });
    }

    private static async Task<string> ReadAsync(HttpRequest request, CancellationToken cancellation)
    {
        char[] buffer = new char[PackFile.MaxLength + 1];
        using StreamReader reader = new(request.Body, Encoding.UTF8);
        int length = await reader.ReadBlockAsync(buffer, cancellation);
        return length <= PackFile.MaxLength ? new string(buffer, 0, length) : throw new PackException(Texts.Say($"Ce fichier n’est pas un pack."));
    }
}
