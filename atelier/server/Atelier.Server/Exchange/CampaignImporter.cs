using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Atelier.Server.Ambiances;
using Atelier.Server.Campaigns;
using Atelier.Server.Data;
using Atelier.Server.Library;
using Atelier.Server.Lore;
using Atelier.Server.Maps;
using Atelier.Server.Sessions;
using Atelier.Server.Systems;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace Atelier.Server.Exchange;

public sealed class CampaignImporter(
    AtelierDatabase database, MediaCatalog catalog, SystemCatalog systems, LibraryFolder folder, IOptions<JsonOptions> json, ILogger<CampaignImporter> logger)
{
    private static readonly TimeSpan WaitingTime = TimeSpan.FromHours(12);

    private readonly JsonSerializerOptions _options = CampaignFile.Strict(json.Value.SerializerOptions);
    private readonly string _waiting = Path.Combine(Path.GetTempPath(), "viginti-imports");

    // Two imports of the same campaign at once would mix their contents.
    private readonly SemaphoreSlim _turn = new(1);

    /// <summary>Keeps the file aside while the person decides what to do with it.</summary>
    public async Task<(Guid Id, CampaignContent Content)> ReceiveAsync(Stream body, CancellationToken cancellation)
    {
        Directory.CreateDirectory(_waiting);
        foreach (string old in Directory.EnumerateFiles(_waiting).Where(path => DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > WaitingTime))
            File.Delete(old);

        Guid id = Guid.NewGuid();
        try
        {
            await using (FileStream file = new(PathOf(id), FileMode.CreateNew, FileAccess.Write))
                await body.CopyToAsync(file, cancellation);
            await using ZipArchive archive = await OpenAsync(id, cancellation);
            return (id, await ReadAsync(archive, cancellation));
        }
        catch
        {
            Forget(id);
            throw;
        }
    }

    public bool IsWaiting(Guid id) => File.Exists(PathOf(id));

    public void Forget(Guid id)
    {
        if (IsWaiting(id))
            File.Delete(PathOf(id));
    }

    /// <summary>Returns the id of the campaign to open.</summary>
    /// <param name="asCopy">Leaves the campaign that is already here alone. Otherwise it is replaced, after a backup.</param>
    public async Task<string> ImportAsync(Guid id, bool asCopy, CancellationToken cancellation)
    {
        await _turn.WaitAsync(cancellation);
        try
        {
            await using ZipArchive archive = await OpenAsync(id, cancellation);
            CampaignContent content = await ReadAsync(archive, cancellation);
            // The files first: if the NAS is off, no campaign has changed yet.
            await ImportMediasAsync(archive, content.Medias, content.Campaign.Game, cancellation);

            CampaignContent? current = await CampaignContent.ReadAsync(database, catalog, systems, content.Campaign.Id, cancellation);
            if (current is not null && asCopy)
                content = content.Copy(Texts.Say($"{content.Campaign.Name} (copie)"), _options);
            else if (current is not null)
            {
                string today = DateTime.Now.ToString("d MMMM yyyy", CultureInfo.CurrentUICulture);
                await WriteAsync(current.Copy(Texts.Say($"{current.Campaign.Name} (avant l’import du {today})"), _options), cancellation);
            }
            if (content.System is { } system)
                await systems.KeepAsync(system, cancellation);
            await WriteAsync(content, cancellation);
            Forget(id);
            return content.Campaign.Id;
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task WriteAsync(CampaignContent content, CancellationToken cancellation)
    {
        string id = content.Campaign.Id;
        content.Campaign.MediaIds.AddRange(content.Medias.Select(media => media.Id).Distinct());
        await database.Lore.ReplaceAllAsync(CampaignCollection.In<LoreEntry>(id), content.Lore, cancellation);
        await database.Ambiances.ReplaceAllAsync(CampaignCollection.In<Ambiance>(id), content.Ambiances, cancellation);
        await database.Maps.ReplaceAllAsync(CampaignCollection.In<GameMap>(id), content.Maps, cancellation);
        await database.MapItems.ReplaceAllAsync(CampaignCollection.In<MapItem>(id), content.MapItems ?? [], cancellation);
        await database.Sessions.ReplaceAllAsync(CampaignCollection.In<Session>(id), content.Sessions, cancellation);
        await database.Scenes.ReplaceAllAsync(CampaignCollection.In<Scene>(id), content.Scenes, cancellation);
        // Last, so that a new campaign only appears once complete.
        await database.Campaigns.PutAsync(Builders<Campaign>.Filter.Empty, [content.Campaign], cancellation);
    }

    private async Task ImportMediasAsync(ZipArchive archive, List<Media> medias, string game, CancellationToken cancellation)
    {
        Dictionary<string, Media> known = (await catalog.GetAsync(medias.Select(media => media.Id), cancellation)).ToDictionary(media => media.Id);
        List<(Media Media, string Name, FoundFile File)> stored = [];
        foreach (Media media in medias.DistinctBy(media => media.Id))
        {
            if (known.GetValueOrDefault(media.Id)?.Path is { } here && File.Exists(folder.FullPath(here)))
                continue;
            string name = FileConventions.CleanFileName(media.Path ?? "");
            bool expected = media.Kind == MediaKind.Image ? FileConventions.IsImage(name) : FileConventions.IsSound(name);
            if (!expected || archive.GetEntry(CampaignFile.NameOf(media)) is not { } entry)
                continue;

            // Creating a missing root would fill the server's disk while the NAS is off.
            if (!Directory.Exists(folder.Root))
                throw new DirectoryNotFoundException(folder.Root);
            await using Stream stream = await entry.OpenAsync(cancellation);
            string target = FileConventions.FolderFor(media.Kind);
            (string temporary, string hash) = await folder.ReceiveAsync(stream, target, cancellation);
            if (hash == media.Id)
            {
                stored.Add((media, name, folder.Keep(temporary, target, name)));
            }
            else
            {
                logger.LogWarning("Fichier abîmé dans l’import, ignoré : {Name}", name);
                File.Delete(temporary);
            }
        }
        await catalog.DescribeAsync(medias.DistinctBy(media => media.Id), game, cancellation);
        foreach ((Media media, _, FoundFile file) in stored)
            await catalog.RegisterAsync(LibraryReader.ToMediaFile(file, media.Id), media.Kind, cancellation);
    }

    private async Task<CampaignContent> ReadAsync(ZipArchive archive, CancellationToken cancellation)
    {
        try
        {
            return await CampaignFile.ReadContentAsync(archive, _options, cancellation);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            throw new CampaignFileException(Texts.Say($"Ce fichier de campagne est abîmé."));
        }
    }

    private async Task<ZipArchive> OpenAsync(Guid id, CancellationToken cancellation)
    {
        FileStream file = File.OpenRead(PathOf(id));
        try
        {
            return await ZipArchive.CreateAsync(file, ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: null, cancellation);
        }
        catch (InvalidDataException)
        {
            await file.DisposeAsync();
            throw new CampaignFileException(Texts.Say($"Ce fichier n’est pas une campagne."));
        }
    }

    private string PathOf(Guid id) => Path.Combine(_waiting, $"{id:N}.campagne");
}
