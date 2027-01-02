using Atelier.Server.Ambiances;
using Atelier.Server.Assistant;
using Atelier.Server.Books;
using Atelier.Server.Campaigns;
using Atelier.Server.Library;
using Atelier.Server.Lore;
using Atelier.Server.Maps;
using Atelier.Server.Sessions;
using Atelier.Server.Systems;
using Atelier.Server.Teams;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;

namespace Atelier.Server.Data;

public sealed class AtelierDatabase
{
    private readonly IMongoDatabase _database;

    static AtelierDatabase() =>
        ConventionRegistry.Register(
            "atelier",
            new ConventionPack { new CamelCaseElementNameConvention(), new EnumRepresentationConvention(BsonType.String) },
            type => type.Namespace?.StartsWith("Atelier.", StringComparison.Ordinal) == true);

    public AtelierDatabase(IConfiguration configuration)
    {
        _database = new MongoClient(configuration["Mongo:Connection"]).GetDatabase(configuration["Mongo:Database"]);
        Campaigns = new(_database.GetCollection<Campaign>("campaigns"));
        Lore = new(_database.GetCollection<LoreEntry>("lore"));
        Ambiances = new(_database.GetCollection<Ambiance>("ambiances"));
        Sessions = new(_database.GetCollection<Session>("sessions"));
        Scenes = new(_database.GetCollection<Scene>("scenes"));
        Maps = new(_database.GetCollection<GameMap>("maps"));
        MapItems = new(_database.GetCollection<MapItem>("mapItems"));
        Systems = _database.GetCollection<StoredPack>("systems");
        BookDocuments = _database.GetCollection<Book>("books");
        Books = new(BookDocuments);
        Teams = _database.GetCollection<StoredTeam>("teams");
        TeamFiles = _database.GetCollection<TeamFile>("teamFiles");
        MediaDocuments = _database.GetCollection<Media>("medias");
        MediaFiles = _database.GetCollection<MediaFile>("mediaFiles");
        Medias = new(MediaDocuments);
        AssistantSettings = _database.GetCollection<AssistantSettings>("assistantSettings");
        AssistantAccesses = _database.GetCollection<AssistantAccess>("assistantAccesses");
        AssistantTokens = _database.GetCollection<AssistantToken>("assistantTokens");
        AssistantChanges = _database.GetCollection<AssistantChange>("assistantChanges");
    }

    public VersionedCollection<Campaign> Campaigns { get; }

    public VersionedCollection<LoreEntry> Lore { get; }

    public VersionedCollection<Ambiance> Ambiances { get; }

    public VersionedCollection<Session> Sessions { get; }

    public VersionedCollection<Scene> Scenes { get; }

    public VersionedCollection<GameMap> Maps { get; }

    public VersionedCollection<MapItem> MapItems { get; }

    /// <summary>The packs imported by people.</summary>
    public IMongoCollection<StoredPack> Systems { get; }

    /// <summary>The PDFs of the game systems.</summary>
    public VersionedCollection<Book> Books { get; }

    /// <summary>The same documents as <see cref="Books"/>, removed ones included.</summary>
    public IMongoCollection<Book> BookDocuments { get; }

    /// <summary>Copies sent by the tables.</summary>
    public IMongoCollection<StoredTeam> Teams { get; }

    /// <summary>Their pictures and their sounds.</summary>
    public IMongoCollection<TeamFile> TeamFiles { get; }

    public VersionedCollection<Media> Medias { get; }

    /// <summary>The same documents as <see cref="Medias"/>, for the searches and the reading of the folder.</summary>
    public IMongoCollection<Media> MediaDocuments { get; }

    public IMongoCollection<MediaFile> MediaFiles { get; }

    public IMongoCollection<AssistantSettings> AssistantSettings { get; }

    public IMongoCollection<AssistantAccess> AssistantAccesses { get; }

    public IMongoCollection<AssistantToken> AssistantTokens { get; }

    public IMongoCollection<AssistantChange> AssistantChanges { get; }

    public async Task CreateIndexesAsync()
    {
        await IndexByCampaignAsync<LoreEntry>("lore");
        await IndexByCampaignAsync<Ambiance>("ambiances");
        await IndexByCampaignAsync<Session>("sessions");
        await IndexByCampaignAsync<Scene>("scenes");
        await IndexByCampaignAsync<GameMap>("maps");
        await IndexByCampaignAsync<MapItem>("mapItems");
        await TeamFiles.Indexes.CreateOneAsync(new CreateIndexModel<TeamFile>(Builders<TeamFile>.IndexKeys.Ascending(file => file.TeamId)));
        await AssistantChanges.Indexes.CreateOneAsync(new CreateIndexModel<AssistantChange>(
            Builders<AssistantChange>.IndexKeys.Ascending(change => change.CampaignId).Descending(change => change.At)));
        // MongoDB removes the tokens by itself once they no longer open anything.
        await AssistantTokens.Indexes.CreateOneAsync(new CreateIndexModel<AssistantToken>(
            Builders<AssistantToken>.IndexKeys.Ascending(token => token.ExpiresAt), new CreateIndexOptions { ExpireAfter = TimeSpan.Zero }));
    }

    /// <summary>The games used to be a closed list, stored under the names of the code.</summary>
    public async Task RenameGamesAsync()
    {
        IMongoCollection<BsonDocument> campaigns = _database.GetCollection<BsonDocument>("campaigns");
        foreach ((string former, string id) in new[] { ("ArsMagica", "ars-magica"), ("Cthulhu", "cthulhu"), ("Shadowrun", "shadowrun"), ("Other", Campaign.OtherGame) })
            await campaigns.UpdateManyAsync(
                Builders<BsonDocument>.Filter.Eq("game", former), Builders<BsonDocument>.Update.Set("game", id));
    }

    public Task PingAsync(CancellationToken cancellation) =>
        _database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: cancellation);

    private Task IndexByCampaignAsync<T>(string collection)
        where T : CampaignDocument =>
        _database.GetCollection<T>(collection).Indexes.CreateOneAsync(
            new CreateIndexModel<T>(Builders<T>.IndexKeys.Ascending(document => document.CampaignId)));
}
