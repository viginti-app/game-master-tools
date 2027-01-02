using Atelier.Server.Data;
using Atelier.Server.Library;
using MongoDB.Driver;

namespace Atelier.Server.Campaigns;

/// <summary>The library of a campaign: its own images and sounds, and those it takes from the common library of its game.</summary>
public static class CampaignMediaEndpoints
{
    public static void MapCampaignMedias(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapCampaignGroup("media");

        group.MapGet("/", async (string campaignId, AtelierDatabase database, MediaCatalog catalog, CancellationToken cancellation) =>
        {
            Campaign? campaign = await database.Campaigns.FindAsync(campaignId, cancellation);
            return await catalog.GetAsync(campaign?.MediaIds ?? [], cancellation);
        });

        group.MapPut("/{id}", async (string campaignId, string id, AtelierDatabase database, MediaCatalog catalog, CancellationToken cancellation) =>
        {
            if (await catalog.FindAsync(id, cancellation) is null)
                return Results.NotFound();
            await database.Campaigns.PatchAsync(
                campaignId, Builders<Campaign>.Update.AddToSet(campaign => campaign.MediaIds, id), cancellation);
            return Results.NoContent();
        });

        group.MapDelete("/{id}", async (string campaignId, string id, AtelierDatabase database, CancellationToken cancellation) =>
        {
            await database.Campaigns.PatchAsync(
                campaignId, Builders<Campaign>.Update.Pull(campaign => campaign.MediaIds, id), cancellation);
            return Results.NoContent();
        });
    }
}
