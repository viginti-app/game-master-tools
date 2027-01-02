using System.Text.Json.Serialization;
using Atelier.Server.Data;
using MongoDB.Bson.Serialization.Attributes;

namespace Atelier.Server.Library;

[JsonConverter(typeof(JsonStringEnumConverter<MediaKind>))]
public enum MediaKind
{
    [JsonStringEnumMemberName("image")]
    Image,

    [JsonStringEnumMemberName("musique")]
    Music,

    [JsonStringEnumMemberName("fond")]
    Background,

    [JsonStringEnumMemberName("effet")]
    Effect,
}

/// <summary>
/// What is known about an image or a sound. Its id is the SHA-256 of the file, so it stays the same
/// when the file is renamed, moved, or copied to another workshop.
/// </summary>
public sealed class Media : VersionedDocument
{
    public required string Name { get; init; }

    public required MediaKind Kind { get; init; }

    public List<string> Tags { get; init; } = [];

    /// <summary>
    /// The game systems whose common library holds it. Without any, it belongs to the campaigns that took it,
    /// or waits to be sorted when there is none. Nothing here changes its id: what uses it never notices a move.
    /// </summary>
    public List<string> Games { get; init; } = [];

    /// <summary>Where the file is, from the root of the library. Null when it is no longer there.</summary>
    public string? Path { get; init; }

    public long Size { get; init; }

    /// <summary>Name, keywords and folders, in the form that searches compare.</summary>
    [JsonIgnore]
    public string SearchText { get; init; } = "";

    public static string BuildSearchText(string name, IEnumerable<string> tags, string? path) =>
        PlainText.From(string.Join(' ', [name, .. tags, path ?? ""]));
}

/// <summary>A file already read: unchanged size and date mean that it need not be read again.</summary>
public sealed class MediaFile
{
    [BsonId]
    public required string Path { get; init; }

    public required long Size { get; init; }

    public required long ModifiedTicks { get; init; }

    public required string MediaId { get; init; }
}
