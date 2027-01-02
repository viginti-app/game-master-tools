using Atelier.Server.Ambiances;
using Atelier.Server.Campaigns;
using Atelier.Server.Data;
using Atelier.Server.Lore;
using Atelier.Server.Maps;
using Atelier.Server.Sessions;
using MongoDB.Driver;

namespace Atelier.Server.Library;

/// <summary>The one of a campaign, or the common one of a game.</summary>
public sealed record MediaLibrary(string? CampaignId = null, string? Game = null)
{
    public bool IsOne => CampaignId is null != Game is null;
}

/// <param name="From">What they leave once in the other one. Null copies them: the same file is then in both.</param>
public sealed record MediaTransfer(List<string> Ids, MediaLibrary To, MediaLibrary? From = null);

/// <param name="Kept">Those that stay in the campaign they come from too, because something there uses them.</param>
public sealed record TransferredMedias(List<Media> Medias, List<string> Kept);

/// <summary>Moves and copies images and sounds between the libraries. Files and ids stay, so nothing that uses them breaks.</summary>
public sealed class MediaTransfers(AtelierDatabase database, MediaCatalog catalog)
{
    /// <summary>Both libraries have to exist.</summary>
    public async Task<TransferredMedias> RunAsync(MediaTransfer transfer, CancellationToken cancellation)
    {
        List<string> ids = [.. (await catalog.GetAsync(transfer.Ids, cancellation)).Select(media => media.Id)];
        // Added first, so that they are never nowhere.
        if (transfer.To.CampaignId is { } target)
            await database.Campaigns.PatchAsync(target, Builders<Campaign>.Update.AddToSetEach(campaign => campaign.MediaIds, ids), cancellation);
        else
            await catalog.ShareAsync(ids, transfer.To.Game!, cancellation);

        List<string> kept = [];
        if (transfer.From is { } from && from != transfer.To)
        {
            if (from.CampaignId is { } source)
            {
                HashSet<string> used = await UsedAsync(source, cancellation);
                kept = [.. ids.Where(used.Contains)];
                await database.Campaigns.PatchAsync(
                    source, Builders<Campaign>.Update.PullAll(campaign => campaign.MediaIds, ids.Except(kept)), cancellation);
            }
            else
            {
                await catalog.UnshareAsync(ids, from.Game!, cancellation);
            }
        }
        return new(await catalog.GetAsync(ids, cancellation), kept);
    }

    /// <summary>The ids of the images and sounds that something in a campaign uses.</summary>
    public async Task<HashSet<string>> UsedAsync(string campaignId, CancellationToken cancellation)
    {
        HashSet<string?> used = [(await database.Campaigns.FindAsync(campaignId, cancellation))?.CoverId];
        foreach (LoreEntry entry in await database.Lore.ListAsync(CampaignCollection.In<LoreEntry>(campaignId), cancellation))
            used.UnionWith([.. entry.ImageIds, entry.PawnId]);
        foreach (Ambiance ambiance in await database.Ambiances.ListAsync(CampaignCollection.In<Ambiance>(campaignId), cancellation))
            used.UnionWith([ambiance.Music.MediaId, .. ambiance.Backgrounds.Select(sound => sound.MediaId), .. ambiance.EffectIds]);
        foreach (Scene scene in await database.Scenes.ListAsync(CampaignCollection.In<Scene>(campaignId), cancellation))
            used.Add(scene.ImageId);
        foreach (GameMap map in await database.Maps.ListAsync(CampaignCollection.In<GameMap>(campaignId), cancellation))
            used.Add(map.ImageId);
        foreach (MapItem item in await database.MapItems.ListAsync(CampaignCollection.In<MapItem>(campaignId), cancellation))
            used.Add(item.ImageId);
        return [.. used.OfType<string>()];
    }
}
