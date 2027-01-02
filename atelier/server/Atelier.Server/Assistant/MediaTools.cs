using System.ComponentModel;
using System.Security;
using System.Text;
using System.Text.Json;
using Atelier.Server.Ambiances;
using Atelier.Server.Campaigns;
using Atelier.Server.Data;
using Atelier.Server.Library;
using Atelier.Server.Lore;
using Atelier.Server.Maps;
using Atelier.Server.Sessions;
using Atelier.Server.Systems;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MongoDB.Bson;
using static Atelier.Server.Assistant.AssistantWriter;

namespace Atelier.Server.Assistant;

public sealed record MediaEdit(
    string Id,
    [property: Description(AssistantWriter.VersionHelp)] int Version,
    string? Name = null,
    [property: Description("A sound can only become another kind of sound.")] MediaKind? Kind = null,
    [property: Description("Replaces all its keywords.")] string[]? Tags = null);

/// <summary>The library and the images and sounds of a campaign. Nothing here deletes a file, nor changes one.</summary>
[McpServerToolType]
public sealed class MediaTools(
    AtelierDatabase database, AssistantWriter writer, AssistantHistory history, MediaCatalog catalog, Thumbnails thumbnails,
    MediaTransfers transfers, SystemCatalog systems, MediaDownloader downloader, UploadLinks links, IHttpContextAccessor http)
{
    private const int MaxViewed = 8;
    private const int MaxEdits = 100;
    private const string KindHelp = "image, or for sounds: musique (music), fond (looping background), effet (one-shot effect).";
    private const string WorkedOn = "The campaign being worked on: its page lists what changes, to be undone.";
    private const string LibraryHelp = "campaign for the library of campaignId, campaign:ID for the one of another campaign, common for the common library of the game of campaignId, common:GAME for the one of another game.";
    private const string SoundHelp = "When it is a sound: musique (music), fond (looping background) or effet (one-shot effect). An image is recognised.";

    [McpServerTool(Name = "search_media", ReadOnly = true, OpenWorld = false)]
    [Description("Finds images and sounds by words of their name, keywords and folder. Gives their ids. common=\"…\" names the games whose common library holds one.")]
    public async Task<string> SearchAsync(
        [Description("All of them must match. Leave out for everything.")] string? words = null,
        [Description(KindHelp)] MediaKind? kind = null,
        [Description("Looks where this campaign can take from: its own library, the common one of its game, and the unsorted files. Leave out for everything, other campaigns included.")] string? campaignId = null,
        [Description("Only there: campaign (what this campaign holds), common (shared by the campaigns of its game) or unsorted (not put anywhere yet). Takes a campaignId.")] MediaShelf? shelf = null,
        [Description("Only those that have no keyword yet.")] bool withoutTags = false,
        [Description("From 1.")] int page = 1,
        CancellationToken cancellation = default)
    {
        Campaign? campaign = campaignId is null ? null : await writer.CampaignAsync(campaignId, cancellation);
        if (shelf is not null && campaign is null)
            throw new McpException("shelf takes a campaignId.");
        page = Math.Clamp(page, 1, 100_000);
        MediaPage found = await catalog.SearchAsync(
            words, kind, (page - 1) * MediaCatalog.PageSize, cancellation, campaign, shelf, withoutTags);
        if (found.Items.Count == 0)
            return found.Total == 0 ? "Nothing found." : $"There is no page {page}: {found.Total} found.";
        long pages = (found.Total + MediaCatalog.PageSize - 1) / MediaCatalog.PageSize;
        return $"{found.Total} found, page {page} of {pages}.\n{string.Join('\n', found.Items.Select(MediaText.Of))}";
    }

    [McpServerTool(Name = "view_images", ReadOnly = true, OpenWorld = false)]
    [Description("Shows small versions of some images of the library, 8 at most.")]
    public async Task<IEnumerable<ContentBlock>> ViewAsync(string[] imageIds, CancellationToken cancellation)
    {
        if (imageIds.Length is 0 or > MaxViewed)
            throw new McpException($"From 1 to {MaxViewed} images at once.");
        List<ContentBlock> shown = [];
        foreach (Media image in await writer.MediasAsync(imageIds, MediaKind.Image, cancellation))
        {
            shown.Add(new TextContentBlock { Text = MediaText.Of(image) });
            shown.Add(await thumbnails.GetAsync(image, cancellation) is { } path
                ? ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(path, cancellation), "image/webp")
                : new TextContentBlock { Text = "This one cannot be shown." });
        }
        return shown;
    }

    [McpServerTool(Name = "add_media_from_link", Destructive = false, OpenWorld = true)]
    [Description("Downloads an image or a sound from a public https link to the file itself, not to a page around it, and adds it to the library of a campaign.")]
    public async Task<string> AddFromLinkAsync(
        string campaignId, string link, [Description("What to call it. Leave out to use the name of the file.")] string? name = null,
        [Description(SoundHelp)] MediaKind sound = MediaKind.Music, CancellationToken cancellation = default)
    {
        await writer.CampaignAsync(campaignId, cancellation);
        if (name is not null)
            Check(name);
        (Media? media, string? refusal) = await downloader.FetchAsync(link, name, SoundKind(sound), cancellation);
        if (media is null)
            throw new McpException(refusal ?? "Not added.");
        await writer.TakeAsync(campaignId, [media], cancellation);
        return $"In the library of the campaign:\n{MediaText.Of(media)}";
    }

    [McpServerTool(Name = "open_upload_link", Destructive = false, OpenWorld = false)]
    [Description("Opens an address that takes images and sounds for 30 minutes, for files that have no public link. What arrives goes to the library of the campaign.")]
    public async Task<string> OpenUploadAsync(
        string campaignId, [Description(SoundHelp)] MediaKind sound = MediaKind.Music, CancellationToken cancellation = default)
    {
        await writer.CampaignAsync(campaignId, cancellation);
        string address = UploadPage.AddressOf(http.HttpContext!.Address(), links.Open(campaignId, SoundKind(sound), writer.AccessId, writer.By));
        return $"""
            {address}

            - With a command: curl -T picture.png {address}/picture.png
            - Or give this address to the person: it opens a page where they pick files, on a phone or a computer.
            Up to {MediaDownloader.MaxSize / 1_000_000} MB a file. Whoever has the address can send files, so give it to nobody else.
            Then read what arrived, with its ids, with read_upload_link.
            """;
    }

    [McpServerTool(Name = "read_upload_link", ReadOnly = true, OpenWorld = false)]
    [Description("Lists what arrived through an upload link.")]
    public async Task<string> ReadUploadAsync(string link, CancellationToken cancellation)
    {
        if (links.Find(UploadPage.KeyOf(link)) is not { } upload || upload.AccessId != writer.AccessId)
            throw new McpException("This upload link is unknown or too old. Use search_media with the campaign to see its images and sounds.");
        List<Media> received = await catalog.GetAsync(upload.Received.Select(media => media.Id), cancellation);
        string state = upload.IsOpen ? "The link is still open." : "The link is closed.";
        return received.Count == 0 ? $"Nothing arrived yet. {state}" : $"{state}\n{string.Join('\n', received.Select(MediaText.Of))}";
    }

    [McpServerTool(Name = "add_media_to_campaign", Destructive = false, OpenWorld = false)]
    [Description("Takes images and sounds into the library of a campaign, to have them at hand there. Those of the common library stay there too. Using one in a document does it too.")]
    public async Task<string> TakeAsync(string campaignId, string[] mediaIds, CancellationToken cancellation)
    {
        await writer.CampaignAsync(campaignId, cancellation);
        if (mediaIds.Length > MaxEdits)
            throw new McpException($"At most {MaxEdits} at once.");
        List<Media> medias = [];
        foreach (string id in mediaIds)
            medias.Add(await writer.MediaAsync(id, cancellation));
        await writer.TakeAsync(campaignId, medias, cancellation);
        return $"In the campaign: {string.Join(", ", medias.Select(media => media.Name))}.";
    }

    [McpServerTool(Name = "move_media", Destructive = false, OpenWorld = false)]
    [Description("Moves images and sounds from a library to another. Nothing that uses them breaks: one that the campaign it leaves still uses stays there too.")]
    public Task<string> MoveAsync(
        [Description(WorkedOn)] string campaignId, string[] mediaIds,
        [Description(LibraryHelp)] string from, [Description(LibraryHelp)] string to, CancellationToken cancellation) =>
        TransferAsync(campaignId, mediaIds, from, to, cancellation);

    [McpServerTool(Name = "copy_media", Destructive = false, OpenWorld = false)]
    [Description("Puts images and sounds in another library, without taking them out of where they are. It stays one file: a new name or new keywords show in both.")]
    public Task<string> CopyAsync(
        [Description(WorkedOn)] string campaignId, string[] mediaIds, [Description(LibraryHelp)] string to, CancellationToken cancellation) =>
        TransferAsync(campaignId, mediaIds, null, to, cancellation);

    private async Task<string> TransferAsync(string campaignId, string[] mediaIds, string? from, string to, CancellationToken cancellation)
    {
        Campaign campaign = await writer.CampaignAsync(campaignId, cancellation);
        if (mediaIds.Length is 0 or > MaxEdits)
            throw new McpException($"From 1 to {MaxEdits} at once.");
        MediaLibrary target = await LibraryAsync(to, campaign, cancellation);
        MediaLibrary? source = from is null ? null : await LibraryAsync(from, campaign, cancellation);
        if (source == target)
            throw new McpException("These are the same library.");
        HashSet<string> used = source?.CampaignId is { } left ? await transfers.UsedAsync(left, cancellation) : [];

        StringBuilder report = new();
        foreach (string id in mediaIds)
        {
            try
            {
                Media media = await writer.MediaAsync(id, cancellation);
                // Added first, so that it is never nowhere.
                if (target.CampaignId is { } taker)
                    await writer.TakeAsync(taker, [media], cancellation);
                string[] games = [.. media.Games.Where(game => game != source?.Game).Append(target.Game).OfType<string>().Distinct()];
                if (!games.SequenceEqual(media.Games))
                {
                    await writer.SaveAsync(
                        AssistantHistory.MediaKind, campaignId, media, media.Version, media.Name, Given(("games", games)), cancellation);
                }
                bool stays = used.Contains(media.Id);
                if (source?.CampaignId is { } giver && !stays
                    && (await writer.CampaignAsync(giver, cancellation)).MediaIds.Contains(media.Id))
                    await history.LeaveMediaAsync(giver, media, writer.By, cancellation);
                report.AppendLine($"\"{media.Name}\" is in {to}.{(stays ? $" It is also still in {from}, which uses it." : "")}");
            }
            catch (McpException error) when (mediaIds.Length > 1)
            {
                // The others are still worth moving.
                report.AppendLine($"{id}: {error.Message}");
            }
        }
        return report.ToString().TrimEnd();
    }

    private async Task<MediaLibrary> LibraryAsync(string library, Campaign campaign, CancellationToken cancellation)
    {
        string[] parts = library.Split(':', 2, StringSplitOptions.TrimEntries);
        string? name = parts.Length == 2 && parts[1].Length > 0 ? parts[1] : null;
        switch (parts[0])
        {
            case "campaign":
                return new(CampaignId: name is null ? campaign.Id : (await writer.CampaignAsync(name, cancellation)).Id);
            case "common":
                if (name is not null && name != campaign.Game && await systems.FindAsync(name, cancellation) is null)
                    throw new McpException($"No game system has the id {name}.");
                return new(Game: name ?? campaign.Game);
            default:
                throw new McpException($"A library is written campaign, campaign:ID, common or common:GAME, not {library}.");
        }
    }

    [McpServerTool(Name = "update_media", Destructive = false, OpenWorld = false)]
    [Description("Changes the name, the kind or the keywords of images and sounds, for all the campaigns that use them. What is left out stays.")]
    public async Task<string> UpdateAsync(
        [Description("The campaign being worked on: the changes are listed there, to be undone.")] string campaignId,
        MediaEdit[] edits, CancellationToken cancellation)
    {
        await writer.CampaignAsync(campaignId, cancellation);
        if (edits.Length is 0 or > MaxEdits)
            throw new McpException($"From 1 to {MaxEdits} at once.");
        StringBuilder report = new();
        foreach (MediaEdit edit in edits)
        {
            try
            {
                Media current = await writer.MediaAsync(edit.Id, cancellation);
                string[]? tags = edit.Tags is null ? null : MediaEndpoints.CleanTags(edit.Tags);
                if (MediaEndpoints.Check(edit.Name ?? current.Name, tags ?? []) is { } refusal)
                    throw new McpException(refusal);
                if (edit.Kind is { } kind && (kind == MediaKind.Image) != (current.Kind == MediaKind.Image))
                    throw new McpException("An image cannot become a sound, nor the other way round.");
                report.AppendLine(await writer.SaveAsync(
                    AssistantHistory.MediaKind, campaignId, current, edit.Version, edit.Name ?? current.Name, Given(
                        ("name", edit.Name?.Trim()),
                        ("kind", edit.Kind?.ToString()),
                        ("tags", tags)), cancellation));
            }
            catch (McpException error) when (edits.Length > 1)
            {
                // The others are still worth saving.
                report.AppendLine($"{edit.Id}: {error.Message}");
            }
        }
        return report.ToString().TrimEnd();
    }

    [McpServerTool(Name = "replace_media", Destructive = false, OpenWorld = false)]
    [Description("Puts an image or a sound in the place of another, everywhere a campaign uses it: cover, lore entries, scenes, ambiances, maps, items. The former one stays in the library.")]
    public async Task<string> ReplaceAsync(
        string campaignId, [Description("The one in use.")] string formerId, [Description("The one to use from now on, of the same kind.")] string newId,
        CancellationToken cancellation)
    {
        Campaign campaign = await writer.CampaignAsync(campaignId, cancellation);
        Media former = await writer.MediaAsync(formerId, cancellation);
        Media next = await writer.MediaAsync(newId, former.Kind, cancellation);
        if (former.Id == next.Id)
            throw new McpException("These are the same file.");

        List<string> changed = [];
        List<string> missed = [];
        async Task SwapAsync<T>(string kind, IEnumerable<T> documents, Func<T, string> nameOf, params string[] fields)
            where T : VersionedDocument
        {
            foreach (T document in documents)
            {
                BsonDocument content = document.ToBsonDocument();
                BsonDocument wanted = new(fields
                    .Where(content.Contains)
                    .Select(field => new BsonElement(field, Swap(content[field], former.Id, next.Id)))
                    .Where(field => field.Value != content[field.Name]));
                if (wanted.ElementCount == 0)
                    continue;
                SaveResult<T> result = await history.ChangeAsync(kind, campaignId, document, document.Version, wanted, writer.By, cancellation);
                (result.Outcome == SaveOutcome.Saved ? changed : missed).Add($"{kind} \"{nameOf(document)}\"");
            }
        }

        await SwapAsync(AssistantHistory.CampaignKind, [campaign], one => one.Name, "coverId");
        await SwapAsync(
            AssistantHistory.LoreKind, await database.Lore.ListAsync(CampaignCollection.In<LoreEntry>(campaignId), cancellation),
            one => one.Name, "imageIds", "pawnId");
        await SwapAsync(
            AssistantHistory.SceneKind, await database.Scenes.ListAsync(CampaignCollection.In<Scene>(campaignId), cancellation),
            one => one.Name, "imageId");
        await SwapAsync(
            AssistantHistory.AmbianceKind, await database.Ambiances.ListAsync(CampaignCollection.In<Ambiance>(campaignId), cancellation),
            one => one.Name, "music", "backgrounds", "effectIds");
        await SwapAsync(
            AssistantHistory.MapKind, await database.Maps.ListAsync(CampaignCollection.In<GameMap>(campaignId), cancellation),
            one => one.Name, "imageId");
        await SwapAsync(
            AssistantHistory.MapItemKind, await database.MapItems.ListAsync(CampaignCollection.In<MapItem>(campaignId), cancellation),
            one => one.Name, "imageId");

        if (changed.Count > 0)
            await writer.TakeAsync(campaignId, [next], cancellation);
        string failures = missed.Count == 0 ? "" : $" Someone was changing these, which still have the former one: {string.Join(", ", missed)}.";
        return changed.Count == 0 && missed.Count == 0
            ? $"Nothing in this campaign uses \"{former.Name}\"."
            : $"\"{next.Name}\" took the place of \"{former.Name}\" in: {string.Join(", ", changed)}.{failures}";
    }

    /// <summary>The same value with one id for another, without a picture or an effect twice in a list.</summary>
    private static BsonValue Swap(BsonValue value, string former, string next) => value switch
    {
        BsonString text when text.Value == former => next,
        BsonArray list => new BsonArray(list.Select(one => Swap(one, former, next)).Distinct()),
        BsonDocument document => new BsonDocument(document.Select(field => new BsonElement(field.Name, Swap(field.Value, former, next)))),
        _ => value,
    };

    private static MediaKind SoundKind(MediaKind kind) =>
        kind == MediaKind.Image ? throw new McpException("sound takes musique, fond or effet.") : kind;
}

/// <summary>Images and sounds as an assistant reads them.</summary>
public static class MediaText
{
    /// <summary>Whole fingerprints would fill the readings. Twelve characters are enough to tell a library apart.</summary>
    private const int IdLength = 12;

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(id))]
    public static string? ShortId(string? id) => id?[..Math.Min(IdLength, id.Length)];

    public static string ShortIds(IEnumerable<string> ids) => string.Join(' ', ids.Select(ShortId));

    public static string Of(MediaKind kind) => JsonSerializer.Serialize(kind).Trim('"');

    public static string Of(Media media)
    {
        string tags = media.Tags.Count == 0 ? "" : $" tags=\"{SecurityElement.Escape(string.Join(", ", media.Tags))}\"";
        string common = media.Games.Count == 0 ? "" : $" common=\"{SecurityElement.Escape(string.Join(' ', media.Games))}\"";
        string file = media.Path is { } path ? $" file=\"{SecurityElement.Escape(path)}\"" : " fileMissing=\"true\"";
        return $"<media id=\"{ShortId(media.Id)}\" version=\"{media.Version}\" kind=\"{Of(media.Kind)}\" name=\"{SecurityElement.Escape(media.Name)}\"{tags}{common}{file}/>";
    }
}
