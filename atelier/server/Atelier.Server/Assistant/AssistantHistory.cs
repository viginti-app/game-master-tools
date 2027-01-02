using Atelier.Server.Campaigns;
using Atelier.Server.Data;
using Atelier.Server.Library;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Atelier.Server.Assistant;

public enum UndoOutcome
{
    Undone,
    Missing,

    /// <summary>Someone wrote over it since: putting the old text back would lose their work.</summary>
    ChangedSince,
}

/// <summary>Writes for the assistants, and keeps what was there before.</summary>
public sealed class AssistantHistory(AtelierDatabase database, MediaCatalog catalog)
{
    public const string CampaignKind = "campaign";
    public const string LoreKind = "lore";
    public const string SessionKind = "session";
    public const string SceneKind = "scene";
    public const string AmbianceKind = "ambiance";
    public const string MapKind = "map";
    public const string MapItemKind = "item";

    /// <summary>Undoing one that was taken into the campaign takes it out again, and never loses a file.</summary>
    public const string MediaKind = "media";

    /// <summary>An image or a sound that left the campaign, for another library.</summary>
    public const string MediaLeftKind = "media-left";

    private const int Shown = 200;

    /// <summary>What says nothing about the content.</summary>
    private static readonly string[] Bookkeeping = ["_id", "version", "updatedAt", "deletedAt", "campaignId"];

    /// <param name="wanted">New values by stored name. Those that are already there are left out.</param>
    public async Task<SaveResult<T>> ChangeAsync<T>(
        string kind, string campaignId, T current, int version, BsonDocument wanted, string by, CancellationToken cancellation)
        where T : VersionedDocument
    {
        if (current.Version != version)
            return new(SaveOutcome.Outdated, current);
        BsonDocument before = current.ToBsonDocument();
        BsonDocument after = new(wanted.Where(field => before.GetValue(field.Name, BsonNull.Value) != field.Value));
        if (after.ElementCount == 0)
            return new(SaveOutcome.Saved, current);

        // Kept first: a change that could not be undone is worse than a line about one that failed.
        AssistantChange change = new(
            NewId(), campaignId, DateTime.UtcNow, by, kind, current.Id, NameOf(before), false,
            new BsonDocument(after.Names.Select(name => new BsonElement(name, before.GetValue(name, BsonNull.Value)))), after);
        await database.AssistantChanges.InsertOneAsync(change, cancellationToken: cancellation);
        SaveResult<T> result = await Collection<T>(kind).UpdateAsync(
            Builders<T>.Filter.Empty, current.Id, version, new BsonDocument("$set", after), cancellation);
        if (result.Outcome != SaveOutcome.Saved)
            await database.AssistantChanges.DeleteOneAsync(one => one.Id == change.Id, cancellation);
        else if (kind == MediaKind)
            await catalog.RefreshSearchAsync(current.Id, cancellation);
        return result;
    }

    public async Task AddAsync<T>(string kind, T document, string by, CancellationToken cancellation)
        where T : CampaignDocument
    {
        BsonDocument content = document.ToBsonDocument();
        foreach (string name in Bookkeeping)
            content.Remove(name);
        await database.AssistantChanges.InsertOneAsync(
            new AssistantChange(
                NewId(), document.CampaignId, DateTime.UtcNow, by, kind, document.Id, document.Name, true, [], content),
            cancellationToken: cancellation);
        await Collection<T>(kind).InsertAsync(document, cancellation);
    }

    /// <summary>Takes an image or a sound into the campaign, if it is not there yet.</summary>
    public async Task TakeMediaAsync(string campaignId, Media media, string by, CancellationToken cancellation)
    {
        if (await database.Campaigns.FindAsync(campaignId, cancellation) is not { } campaign || campaign.MediaIds.Contains(media.Id))
            return;
        await database.AssistantChanges.InsertOneAsync(
            new AssistantChange(NewId(), campaignId, DateTime.UtcNow, by, MediaKind, media.Id, media.Name, true, [], []),
            cancellationToken: cancellation);
        await database.Campaigns.PatchAsync(
            campaignId, Builders<Campaign>.Update.AddToSet(one => one.MediaIds, media.Id), cancellation);
    }

    /// <summary>Takes an image or a sound out of the library of a campaign.</summary>
    public async Task LeaveMediaAsync(string campaignId, Media media, string by, CancellationToken cancellation)
    {
        await database.AssistantChanges.InsertOneAsync(
            new AssistantChange(NewId(), campaignId, DateTime.UtcNow, by, MediaLeftKind, media.Id, media.Name, false, [], []),
            cancellationToken: cancellation);
        await database.Campaigns.PatchAsync(
            campaignId, Builders<Campaign>.Update.Pull(one => one.MediaIds, media.Id), cancellation);
    }

    /// <summary>The latest first.</summary>
    public Task<List<AssistantChange>> ListAsync(string campaignId, CancellationToken cancellation) => database.AssistantChanges
        .Find(change => change.CampaignId == campaignId)
        .SortByDescending(change => change.At).ThenByDescending(change => change.Id)
        .Limit(Shown)
        .ToListAsync(cancellation);

    public async Task<UndoOutcome> UndoAsync(string campaignId, string changeId, CancellationToken cancellation)
    {
        AssistantChange? change = await database.AssistantChanges
            .Find(one => one.Id == changeId && one.CampaignId == campaignId).FirstOrDefaultAsync(cancellation);
        if (change is null)
            return UndoOutcome.Missing;
        if (change.UndoneAt is not null)
            return UndoOutcome.Undone;
        UndoOutcome outcome = change.Kind switch
        {
            CampaignKind => await UndoAsync<Campaign>(change, cancellation),
            LoreKind => await UndoAsync<Lore.LoreEntry>(change, cancellation),
            SessionKind => await UndoAsync<Sessions.Session>(change, cancellation),
            AmbianceKind => await UndoAsync<Ambiances.Ambiance>(change, cancellation),
            MapKind => await UndoAsync<Maps.GameMap>(change, cancellation),
            MapItemKind => await UndoAsync<Maps.MapItem>(change, cancellation),
            MediaKind when change.Created => await PutMediaBackAsync(change, Builders<Campaign>.Update.Pull(campaign => campaign.MediaIds, change.DocumentId), cancellation),
            MediaLeftKind => await PutMediaBackAsync(change, Builders<Campaign>.Update.AddToSet(campaign => campaign.MediaIds, change.DocumentId), cancellation),
            MediaKind => await UndoAsync<Media>(change, cancellation),
            _ => await UndoAsync<Sessions.Scene>(change, cancellation),
        };
        if (outcome == UndoOutcome.Undone)
        {
            await database.AssistantChanges.UpdateOneAsync(
                one => one.Id == changeId,
                Builders<AssistantChange>.Update.Set(one => one.UndoneAt, DateTime.UtcNow),
                cancellationToken: cancellation);
        }
        return outcome;
    }

    private async Task<UndoOutcome> PutMediaBackAsync(
        AssistantChange change, UpdateDefinition<Campaign> medias, CancellationToken cancellation)
    {
        await database.Campaigns.PatchAsync(change.CampaignId, medias, cancellation);
        return UndoOutcome.Undone;
    }

    private async Task<UndoOutcome> UndoAsync<T>(AssistantChange change, CancellationToken cancellation)
        where T : VersionedDocument
    {
        VersionedCollection<T> collection = Collection<T>(change.Kind);
        // Already thrown away: that is what undoing a new document would do.
        if (await collection.FindAsync(change.DocumentId, cancellation) is not { } current)
            return change.Created ? UndoOutcome.Undone : UndoOutcome.Missing;
        BsonDocument now = current.ToBsonDocument();
        if (change.After.Any(field => now.GetValue(field.Name, BsonNull.Value) != field.Value))
            return UndoOutcome.ChangedSince;
        FilterDefinition<T> everything = Builders<T>.Filter.Empty;
        if (change.Created)
            return await collection.DeleteAsync(everything, current.Id, cancellation) ? UndoOutcome.Undone : UndoOutcome.Missing;
        SaveResult<T> result = await collection.UpdateAsync(
            everything, current.Id, current.Version, new BsonDocument("$set", change.Before), cancellation);
        if (change.Kind == MediaKind)
            await catalog.RefreshSearchAsync(current.Id, cancellation);
        return result.Outcome switch
        {
            SaveOutcome.Saved => UndoOutcome.Undone,
            SaveOutcome.Outdated => UndoOutcome.ChangedSince,
            _ => UndoOutcome.Missing,
        };
    }

    private VersionedCollection<T> Collection<T>(string kind)
        where T : VersionedDocument => (VersionedCollection<T>)(object)(kind switch
        {
            CampaignKind => database.Campaigns,
            LoreKind => database.Lore,
            SessionKind => database.Sessions,
            SceneKind => database.Scenes,
            AmbianceKind => database.Ambiances,
            MapKind => database.Maps,
            MapItemKind => database.MapItems,
            MediaKind => database.Medias,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        });

    private static string NameOf(BsonDocument document) => document["name"].AsString;

    private static string NewId() => Guid.CreateVersion7().ToString();
}
