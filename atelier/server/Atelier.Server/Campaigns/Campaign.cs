using System.Text.Json.Serialization;
using Atelier.Server.Data;

namespace Atelier.Server.Campaigns;

public sealed class Campaign : VersionedDocument
{
    public required string Name { get; set; }

    /// <summary>Of a campaign played without a pack.</summary>
    public const string OtherGame = "autre";

    /// <summary>The id of a pack, see <see cref="Systems.SystemCatalog"/>.</summary>
    public required string Game { get; init; }

    /// <summary>Markdown.</summary>
    public string Text { get; init; } = "";

    /// <summary>The image of its cover, among its medias. Without one, the cover is plain.</summary>
    public string? CoverId { get; init; }

    /// <summary>Its library: its own images and sounds, and those taken from the common one. Has its own addresses, see <see cref="CampaignMediaEndpoints"/>.</summary>
    [JsonIgnore]
    public List<string> MediaIds { get; init; } = [];
}
