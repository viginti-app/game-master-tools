using System.Text.Json.Serialization;
using Atelier.Server.Data;
using MongoDB.Bson.Serialization.Attributes;

namespace Atelier.Server.Books;

[JsonConverter(typeof(JsonStringEnumConverter<BookKind>))]
public enum BookKind
{
    [JsonStringEnumMemberName("rules")]
    Rules,

    [JsonStringEnumMemberName("companion")]
    Companion,
}

/// <summary>A PDF of a game system, shared by all the campaigns that use it. It never goes into a campaign file.</summary>
public sealed class Book : VersionedDocument
{
    /// <summary>The id of its game system.</summary>
    public required string Game { get; init; }

    public required string Name { get; init; }

    public required BookKind Kind { get; init; }

    public bool VisibleToPlayers { get; init; }

    /// <summary>Null when the file opens but its pages could not be read.</summary>
    public int? Pages { get; init; }

    /// <summary>False for scanned pages: there are only pictures to look at, and no words to search.</summary>
    public bool Searchable { get; init; }

    public required long Size { get; init; }

    /// <summary>Where the file is, from the root of the library.</summary>
    public required string Path { get; init; }

    /// <summary>The SHA-256 of the file.</summary>
    [JsonIgnore]
    public string Hash { get; init; } = "";

    /// <summary>Whether the file is missing from the library right now.</summary>
    [BsonIgnore]
    public bool Missing { get; set; }
}
