using Atelier.Server.Campaigns;
using Atelier.Server.Data;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;
using Viginti.Rules;

namespace Atelier.Server.Library;

public sealed record MediaChanges(int Version, string Name, MediaKind Kind, List<string> Tags);

public static class MediaEndpoints
{
    private const int MaxTags = 50;
    private const int MaxTransferred = 1000;

    public static void MapMedias(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/api/media");

        // With a campaign, what belongs to the others stays out.
        group.MapGet("/", async (
            string? search, string? type, int? skip, string? campaign, string? shelf,
            MediaCatalog catalog, AtelierDatabase database, CancellationToken cancellation) =>
        {
            Campaign? reader = campaign is null ? null : await database.Campaigns.FindAsync(campaign, cancellation);
            return campaign is not null && reader is null
                ? Results.NotFound()
                : Results.Ok(await catalog.SearchAsync(
                    search, ParseKind(type), Math.Max(0, skip ?? 0), cancellation, reader, ParseShelf(shelf)));
        });

        group.MapPut("/unsorted/{game}", async (string game, string? search, string? type, MediaCatalog catalog, CancellationToken cancellation) =>
        {
            if (!PackFile.IsIdentifier(game))
                return Results.BadRequest(Texts.Say($"Ce jeu n’existe pas."));
            await catalog.ShareUnsortedAsync(search, ParseKind(type), game, cancellation);
            return Results.NoContent();
        });

        group.MapGet("/status", (LibraryReader reader) => reader.Status);

        group.MapPut("/scan", (LibraryReader reader) =>
        {
            reader.RequestReading();
            return Results.Accepted();
        });

        group.MapPost("/transfers", async (MediaTransfer input, MediaTransfers transfers, AtelierDatabase database, CancellationToken cancellation) =>
        {
            if (input.Ids.Count > MaxTransferred)
                return Results.BadRequest(Texts.Say($"Trop de fichiers à la fois."));
            foreach (MediaLibrary library in new[] { input.To, input.From }.OfType<MediaLibrary>())
            {
                if (!library.IsOne || (library.Game is { } game && !PackFile.IsIdentifier(game)))
                    return Results.BadRequest(Texts.Say($"Ce jeu n’existe pas."));
                if (library.CampaignId is { } campaign && !await database.Campaigns.ExistsAsync(campaign, cancellation))
                    return Results.NotFound();
            }
            return Results.Ok(await transfers.RunAsync(input, cancellation));
        });

        // The file is the whole body: a form would be copied to a temporary folder first.
        group.MapPut("/files/{fileName}", ReceiveAsync).WithMetadata(new DisableRequestSizeLimitAttribute());

        group.MapPut("/{id}", async (string id, MediaChanges input, MediaCatalog catalog, AtelierDatabase database, CancellationToken cancellation) =>
        {
            string[] tags = CleanTags(input.Tags);
            if (Check(input.Name, tags) is { } refusal)
                return Results.BadRequest(refusal);
            if (await catalog.FindAsync(id, cancellation) is not { } media)
                return Results.NotFound();
            if (input.Kind == MediaKind.Image != (media.Kind == MediaKind.Image))
                return Results.BadRequest(Texts.Say($"Une image ne peut pas devenir un son, ni l’inverse."));

            string name = input.Name.Trim();
            UpdateDefinition<Media> changes = Builders<Media>.Update
                .Set(other => other.Name, name)
                .Set(other => other.Kind, input.Kind)
                .Set(other => other.Tags, [.. tags])
                .Set(other => other.SearchText, Media.BuildSearchText(name, tags, media.Path));
            return (await database.Medias.UpdateAsync(Builders<Media>.Filter.Empty, id, input.Version, changes, cancellation)).ToHttp();
        });

        group.MapGet("/{id}/file", async (string id, MediaCatalog catalog, LibraryFolder folder, HttpContext http) =>
            await catalog.FindAsync(id, http.RequestAborted) is { Path: { } path }
                ? SendFile(http, folder.FullPath(path), FileConventions.ContentType(path))
                : Results.NotFound());

        group.MapGet("/{id}/thumbnail", async (string id, MediaCatalog catalog, LibraryFolder folder, Thumbnails thumbnails, HttpContext http) =>
        {
            if (await catalog.FindAsync(id, http.RequestAborted) is not { Path: { } path, Kind: MediaKind.Image } image)
                return Results.NotFound();
            return await thumbnails.GetAsync(image, http.RequestAborted) is { } thumbnail
                ? SendFile(http, thumbnail, "image/webp")
                : SendFile(http, folder.FullPath(path), FileConventions.ContentType(path));
        });
    }

    public static string[] CleanTags(IEnumerable<string> tags) => [.. tags.Select(tag => tag.Trim()).Where(tag => tag.Length > 0).Distinct()];

    /// <summary>Returns the reason for the refusal, or null when everything fits.</summary>
    public static string? Check(string name, string[] tags) =>
        TextRules.Check(name)
        ?? (tags.Length > MaxTags || tags.Any(tag => tag.Length > TextRules.NameLength) ? Texts.Say($"Trop de mots-clés.") : null);

    /// <param name="game">Puts it in the common library of this game. Left out, a campaign is about to take it.</param>
    private static async Task<IResult> ReceiveAsync(
        string fileName, string? type, string? game, HttpRequest request, MediaIntake intake, MediaCatalog catalog, CancellationToken cancellation)
    {
        if (game is not null && !PackFile.IsIdentifier(game))
            return Results.BadRequest(Texts.Say($"Ce jeu n’existe pas."));
        string name = FileConventions.CleanFileName(fileName);
        bool image = FileConventions.IsImage(name);
        if (!image && !FileConventions.IsSound(name))
            return Results.BadRequest(Texts.Say($"Ce format n’est pas pris en charge."));
        MediaKind kind = image ? MediaKind.Image : ParseKind(type) is { } chosen and not MediaKind.Image ? chosen : MediaKind.Music;
        (Media? media, IResult? refusal) = await intake.ReceiveAsync(request.Body, name, kind, cancellation);
        if (media is null)
            return refusal!;
        if (game is not null)
            await catalog.ShareAsync([media.Id], game, cancellation);
        return Results.Ok(await catalog.FindAsync(media.Id, cancellation));
    }

    /// <summary>The address contains the hash of the content, so what it returns never changes.</summary>
    private static IResult SendFile(HttpContext http, string path, string contentType)
    {
        if (!File.Exists(path))
            return Results.NotFound();
        http.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(path, contentType, enableRangeProcessing: true);
    }

    private static MediaShelf? ParseShelf(string? shelf) => shelf switch
    {
        "campaign" => MediaShelf.Campaign,
        "common" => MediaShelf.Common,
        "unsorted" => MediaShelf.Unsorted,
        _ => null,
    };

    private static MediaKind? ParseKind(string? type) => type switch
    {
        "image" => MediaKind.Image,
        "musique" => MediaKind.Music,
        "fond" => MediaKind.Background,
        "effet" => MediaKind.Effect,
        _ => null,
    };
}
