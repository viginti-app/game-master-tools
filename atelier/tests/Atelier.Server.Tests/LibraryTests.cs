using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Atelier.Server.Ambiances;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using SkiaSharp;

namespace Atelier.Server.Tests;

// One test unplugs the library: those that need it run in turn.
[Collection("Library")]
public sealed class LibraryTests(AtelierFixture atelier) : IAsyncLifetime
{
    private readonly HttpClient _client = atelier.Client;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>A file that every test can count on: a library never becomes empty by accident.</summary>
    public async ValueTask InitializeAsync()
    {
        Write("musiques/temoin.mp3", "témoin");
        await ReadFolderAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Files_dropped_in_the_folder_are_described_from_their_names()
    {
        Write("effets/églises/cloche_fêlée 1.wav", "cloche");
        Write("#1 thème.mp3", "thème");
        Write("effets/notes.txt", "pas un son");
        Write("@eaDir/cloche copie.wav", "dossier du NAS");
        await ReadFolderAsync();

        JsonNode bell = await FindOneAsync("cloche");
        Assert.Equal("Cloche fêlée 1", (string?)bell["name"]);
        Assert.Equal("effet", (string?)bell["kind"]);
        Assert.Equal(bell["id"]!.ToString(), (await FindOneAsync("EGLISES felee"))["id"]!.ToString());
        Assert.Equal("musique", (string?)(await FindOneAsync("thème"))["kind"]);
        Assert.Empty(await SearchAsync("notes"));
    }

    [Fact]
    public async Task A_moved_file_keeps_its_description_and_a_deleted_one_disappears()
    {
        Write("musiques/avant.mp3", "danse");
        await ReadFolderAsync();
        JsonNode media = await FindOneAsync("avant");
        media["name"] = "Danse de village";
        media["tags"] = new JsonArray("fête", " taverne ", "fête", "");
        JsonNode saved = await ReadAsync(await _client.PutAsJsonAsync($"/api/media/{media["id"]}", media, Cancellation));
        Assert.Equal("""["fête","taverne"]""", saved["tags"]!.ToJsonString(Relaxed));

        Directory.CreateDirectory(Path.Combine(atelier.LibraryRoot, "effets"));
        File.Move(FullPath("musiques/avant.mp3"), FullPath("effets/apres.mp3"));
        await ReadFolderAsync();
        JsonNode moved = await FindOneAsync("fete taverne");
        Assert.Equal((string?)media["id"], (string?)moved["id"]);
        Assert.Equal("Danse de village", (string?)moved["name"]);
        Assert.Equal("musique", (string?)moved["kind"]);
        Assert.Equal("effets/apres.mp3", (string?)moved["path"]);

        File.Delete(FullPath("effets/apres.mp3"));
        await ReadFolderAsync();
        Assert.Empty(await SearchAsync("danse"));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/media/{media["id"]}/file", Cancellation)).StatusCode);

        Write("musiques/retour.mp3", "danse");
        await ReadFolderAsync();
        Assert.Equal("Danse de village", (string?)(await FindOneAsync("danse"))["name"]);
    }

    [Fact]
    public async Task An_unmounted_drive_does_not_empty_the_library()
    {
        Write("musiques/durable.mp3", "durable");
        await ReadFolderAsync();
        string elsewhere = atelier.LibraryRoot + "-debranche";
        Directory.Move(atelier.LibraryRoot, elsewhere);
        try
        {
            Assert.Equal("missing", await ReadFolderAsync());
            Assert.Equal(HttpStatusCode.InsufficientStorage, (await UploadAsync("x.mp3", "effet", "x"u8.ToArray())).StatusCode);
            Assert.False(Directory.Exists(atelier.LibraryRoot));
            Directory.CreateDirectory(atelier.LibraryRoot);
            Assert.Equal("missing", await ReadFolderAsync());
            Assert.Single(await SearchAsync("durable"));
            Directory.Delete(atelier.LibraryRoot);
        }
        finally
        {
            Directory.Move(elsewhere, atelier.LibraryRoot);
        }
        Assert.Equal("ready", await ReadFolderAsync());
    }

    [Fact]
    public async Task An_upload_is_stored_once_and_can_be_played_from_the_middle()
    {
        byte[] sound = Encoding.UTF8.GetBytes("un orage lointain");
        JsonNode first = await ReadAsync(await UploadAsync("Orage: loin?.wav", "fond", sound));
        Assert.Equal("fond", (string?)first["kind"]);
        Assert.Equal("ambiances/Orage- loin-.wav", (string?)first["path"]);
        JsonNode second = await ReadAsync(await UploadAsync("copie.wav", "effet", sound));
        Assert.Equal((string?)first["path"], (string?)second["path"]);
        JsonNode homonym = await ReadAsync(await UploadAsync("Orage: loin?.wav", "fond", "autre"u8.ToArray()));
        Assert.Equal("ambiances/Orage- loin- (2).wav", (string?)homonym["path"]);

        using HttpRequestMessage request = new(HttpMethod.Get, $"/api/media/{first["id"]}/file");
        request.Headers.Range = new RangeHeaderValue(3, 7);
        HttpResponseMessage part = await _client.SendAsync(request, Cancellation);
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal("orage", await part.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal("audio/wav", part.Content.Headers.ContentType!.MediaType);

        await ReadFolderAsync();
        Assert.Equal(2, (await SearchAsync("orage")).Count);
        Assert.Empty(Directory.GetFiles(atelier.LibraryRoot, ".envoi-*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
    }

    [Theory]
    [InlineData("..%2F..%2Fpirate.mp3", HttpStatusCode.OK)]
    [InlineData("virus.html", HttpStatusCode.BadRequest)]
    [InlineData("dessin.svg", HttpStatusCode.BadRequest)]
    public async Task An_upload_cannot_leave_the_library_or_bring_a_page(string name, HttpStatusCode expected)
    {
        HttpResponseMessage answer = await _client.PutAsync(
            $"/api/media/files/{name}", new ByteArrayContent("contenu"u8.ToArray()), Cancellation);
        Assert.Equal(expected, answer.StatusCode);
        if (expected == HttpStatusCode.OK)
            Assert.Equal("musiques/pirate.mp3", (string?)(await ReadAsync(answer))["path"]);
    }

    [Fact]
    public async Task An_image_has_a_thumbnail()
    {
        using SKBitmap bitmap = new(2000, 1000);
        bitmap.Erase(SKColors.DarkRed);
        using SKData jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        JsonNode image = await ReadAsync(await UploadAsync("carte.jpg", "effet", jpeg.ToArray()));
        Assert.Equal("image", (string?)image["kind"]);

        byte[] thumbnail = await _client.GetByteArrayAsync($"/api/media/{image["id"]}/thumbnail", Cancellation);
        SKImageInfo info = SKBitmap.DecodeBounds(thumbnail);
        Assert.Equal((480, 240), (info.Width, info.Height));

        image["kind"] = "effet";
        HttpResponseMessage refused = await _client.PutAsJsonAsync($"/api/media/{image["id"]}", image, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task An_image_that_cannot_be_decoded_is_sent_as_it_is()
    {
        JsonNode image = await ReadAsync(await UploadAsync("abimee.png", "", "pas une image"u8.ToArray()));
        Assert.Equal("pas une image", await _client.GetStringAsync($"/api/media/{image["id"]}/thumbnail", Cancellation));
    }

    [Fact]
    public async Task A_campaign_takes_medias_from_the_library()
    {
        JsonNode media = await ReadAsync(await UploadAsync("marche.mp3", "musique", "marche"u8.ToArray()));
        JsonNode campaign = await ReadAsync(await _client.PostAsJsonAsync("/api/campaigns", new { name = "C", game = "autre" }, Cancellation));
        string medias = $"/api/campaigns/{campaign["id"]}/media";

        await _client.PutAsync($"{medias}/{media["id"]}", null, Cancellation);
        await _client.PutAsync($"{medias}/{media["id"]}", null, Cancellation);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PutAsync($"{medias}/inconnu", null, Cancellation)).StatusCode);
        Assert.Single((await _client.GetFromJsonAsync<JsonArray>(medias, Cancellation))!);

        campaign["text"] = "écrit en même temps";
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"/api/campaigns/{campaign["id"]}", campaign, Cancellation)).StatusCode);
        Assert.Single((await _client.GetFromJsonAsync<JsonArray>(medias, Cancellation))!);

        await _client.DeleteAsync($"{medias}/{media["id"]}", Cancellation);
        Assert.Empty((await _client.GetFromJsonAsync<JsonArray>(medias, Cancellation))!);
    }

    [Fact]
    public async Task Each_campaign_has_its_library_and_each_game_a_common_one()
    {
        async Task<string> CreateAsync(string game) => (string)(await ReadAsync(
            await _client.PostAsJsonAsync("/api/campaigns", new { name = "C", game }, Cancellation)))["id"]!;
        async Task<string[]> NamesAsync(string campaign, string shelf = "") =>
            [.. ((JsonArray)(await _client.GetFromJsonAsync<JsonNode>($"/api/media?search=rangement&campaign={campaign}&shelf={shelf}", Cancellation))!["items"]!)
                .Select(media => (string)media!["name"]!)];
        string first = await CreateAsync("jeu-a");
        string second = await CreateAsync("jeu-a");
        string other = await CreateAsync("jeu-b");

        JsonNode portrait = await ReadAsync(await UploadAsync("rangement portrait.png", "", "portrait"u8.ToArray()));
        Assert.Equal(["Rangement portrait"], await NamesAsync(other, "unsorted"));
        await _client.PutAsync($"/api/campaigns/{first}/media/{portrait["id"]}", null, Cancellation);
        Assert.Equal(["Rangement portrait"], await NamesAsync(first, "campaign"));
        Assert.Empty(await NamesAsync(first, "common"));
        Assert.Empty(await NamesAsync(second));

        JsonNode place = await ReadAsync(await _client.PutAsync(
            "/api/media/files/rangement%20lieu.png?game=jeu-a", new ByteArrayContent("lieu"u8.ToArray()), Cancellation));
        Assert.Equal("""["jeu-a"]""", place["games"]!.ToJsonString());
        Assert.Equal(["Rangement lieu"], await NamesAsync(second, "common"));
        Assert.Empty(await NamesAsync(other));

        async Task<JsonNode> TransferAsync(JsonNode media, object to, object? from = null) => await ReadAsync(await _client.PostAsJsonAsync(
            "/api/media/transfers", new { ids = new[] { (string)media["id"]! }, to, from }, Cancellation));
        await TransferAsync(place, new { game = "jeu-b" });
        Assert.Equal(["Rangement lieu"], await NamesAsync(other));
        Assert.Equal(["Rangement lieu"], await NamesAsync(second));
        await TransferAsync(place, new { campaignId = second }, new { game = "jeu-a" });
        await TransferAsync(place, new { campaignId = second }, new { game = "jeu-b" });
        Assert.Equal(["Rangement lieu"], await NamesAsync(second, "campaign"));
        Assert.Empty(await NamesAsync(other));
        Assert.Equal(["Rangement portrait"], await NamesAsync(first));

        // A cover cannot leave its campaign.
        await _client.PutAsJsonAsync($"/api/campaigns/{first}", new { version = 1, name = "C", game = "jeu-a", text = "", coverId = (string)portrait["id"]! }, Cancellation);
        JsonNode moved = await TransferAsync(portrait, new { campaignId = second }, new { campaignId = first });
        Assert.Single(moved["kept"]!.AsArray());
        Assert.Equal(["Rangement portrait"], await NamesAsync(first));
        moved = await TransferAsync(portrait, new { game = "jeu-a" }, new { campaignId = second });
        Assert.Empty(moved["kept"]!.AsArray());
        Assert.Equal(["Rangement lieu"], await NamesAsync(second, "campaign"));
        await TransferAsync(portrait, new { campaignId = first }, new { game = "jeu-a" });

        foreach (object wrong in new object[] { new { }, new { campaignId = first, game = "jeu-a" }, new { game = "../x" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/media/transfers", new { ids = Array.Empty<string>(), to = wrong }, Cancellation)).StatusCode);

        Write("effets/rangement pluie.wav", "pluie");
        await ReadFolderAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PutAsync("/api/media/unsorted/jeu-b?search=rangement", null, Cancellation)).StatusCode);
        Assert.Equal(["Rangement pluie"], await NamesAsync(other, "common"));
        Assert.Equal(["Rangement portrait"], await NamesAsync(first));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/media?campaign=inconnue", Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Files_described_before_the_common_libraries_wait_to_be_sorted()
    {
        JsonNode media = await ReadAsync(await UploadAsync("ancien grelot.mp3", "effet", "ancien grelot"u8.ToArray()));
        await atelier.Medias.UpdateOneAsync(
            new BsonDocument("_id", (string)media["id"]!), new BsonDocument("$unset", new BsonDocument("games", "")), cancellationToken: Cancellation);
        JsonNode campaign = await ReadAsync(await _client.PostAsJsonAsync("/api/campaigns", new { name = "C", game = "jeu-c" }, Cancellation));
        JsonNode found = (await _client.GetFromJsonAsync<JsonNode>($"/api/media?search=ancien&campaign={campaign["id"]}&shelf=unsorted", Cancellation))!;
        Assert.Equal("[]", Assert.Single(found["items"]!.AsArray())!["games"]!.ToJsonString());
        await _client.PutAsync("/api/media/unsorted/jeu-c?search=ancien", null, Cancellation);
        Assert.Equal("""["jeu-c"]""", (await FindOneAsync("ancien"))["games"]!.ToJsonString());
    }

    [Fact]
    public async Task An_ambiance_keeps_its_settings()
    {
        JsonNode campaign = await ReadAsync(await _client.PostAsJsonAsync("/api/campaigns", new { name = "C", game = "autre" }, Cancellation));
        string ambiances = $"/api/campaigns/{campaign["id"]}/ambiances";
        JsonNode ambiance = await ReadAsync(await _client.PostAsJsonAsync(ambiances, new { name = "Auberge" }, Cancellation));
        ambiance["music"] = JsonNode.Parse("""{"mode":"jouer","mediaId":"m1","volume":60}""");
        ambiance["backgrounds"] = JsonNode.Parse("""[{"mediaId":"f1","volume":40},{"mediaId":"f2","volume":0}]""");
        ambiance["effectIds"] = new JsonArray("e1");
        ambiance["light"] = JsonNode.Parse("""{"color":"#ffb347","power":80,"movement":"bougie","color2":"#ff0000","color3":null}""");
        ambiance["general"] = true;
        Assert.Equal(HttpStatusCode.OK, (await _client.PutAsJsonAsync($"{ambiances}/{ambiance["id"]}", ambiance, Cancellation)).StatusCode);

        JsonNode read = Assert.Single((await _client.GetFromJsonAsync<JsonArray>(ambiances, Cancellation))!)!;
        foreach (string field in new[] { "music", "backgrounds", "effectIds", "light", "general" })
            Assert.Equal(ambiance[field]!.ToJsonString(), read[field]!.ToJsonString());

        foreach (string light in new[] { """{"color":"red","power":80}""", """{"color":"#ffffff","color2":"red","power":80}""", """{"color":"#ffffff","color3":"#ffffff","power":80}""" })
        {
            read["light"] = JsonNode.Parse(light);
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PutAsJsonAsync($"{ambiances}/{read["id"]}", read, Cancellation)).StatusCode);
        }
    }

    [Fact]
    public void A_light_saved_before_the_movements_stays_still()
    {
        BsonDocument saved = BsonDocument.Parse("""{"_id":"a1","campaignId":"c1","name":"Auberge","light":{"color":"#ffb347","power":80}}""");
        Assert.Equal(new AmbianceLight("#ffb347", 80, LightMovement.Fixed), BsonSerializer.Deserialize<Ambiance>(saved).Light);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Relaxed =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private string FullPath(string relative) => Path.Combine(atelier.LibraryRoot, relative);

    /// <summary>Old enough not to be taken for a copy in progress.</summary>
    private void Write(string relative, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FullPath(relative))!);
        File.WriteAllText(FullPath(relative), content);
        File.SetLastWriteTimeUtc(FullPath(relative), DateTime.UtcNow.AddHours(-1));
    }

    /// <returns>The state once the reading is over.</returns>
    private async Task<string> ReadFolderAsync()
    {
        // The reading in progress, if any, may have started too early: wait for a whole one after it.
        for (int i = 0; i < 2; i++)
        {
            await _client.PutAsync("/api/media/scan", null, Cancellation);
            await Task.Delay(150, Cancellation);
            while (await StateAsync() == "reading")
                await Task.Delay(20, Cancellation);
        }
        return await StateAsync();
    }

    private async Task<string> StateAsync() =>
        (string)(await _client.GetFromJsonAsync<JsonNode>("/api/media/status", Cancellation))!["state"]!;

    private Task<HttpResponseMessage> UploadAsync(string name, string type, byte[] content) =>
        _client.PutAsync($"/api/media/files/{Uri.EscapeDataString(name)}?type={type}", new ByteArrayContent(content), Cancellation);

    private async Task<JsonArray> SearchAsync(string query) =>
        (JsonArray)(await _client.GetFromJsonAsync<JsonNode>($"/api/media?search={Uri.EscapeDataString(query)}", Cancellation))!["items"]!;

    private async Task<JsonNode> FindOneAsync(string query) => Assert.Single(await SearchAsync(query))!;

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage answer)
    {
        Assert.True(answer.IsSuccessStatusCode, $"{answer.StatusCode} {await answer.Content.ReadAsStringAsync(Cancellation)}");
        return (await answer.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!;
    }
}
