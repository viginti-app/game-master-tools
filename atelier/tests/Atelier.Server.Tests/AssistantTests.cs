using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;
using Atelier.Server.Library;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SkiaSharp;

namespace Atelier.Server.Tests;

/// <summary>The port of the assistants, through the client of the protocol or as the Internet may knock on it.</summary>
public sealed class AssistantTests(AtelierFixture atelier) : IAsyncLifetime
{
    private const string Back = "http://localhost:7777/callback";
    private const string Verifier = "a-verifier-long-enough-for-the-rule-of-43-characters";

    private readonly HttpClient _workshop = atelier.Client;
    private readonly HttpClient _outside = new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(atelier.AssistantUrl) };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        // Takes back whatever the test before had opened.
        await SetAddressAsync("");
        await SetAddressAsync(atelier.AssistantUrl);
    }

    public ValueTask DisposeAsync()
    {
        _outside.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Nothing_of_the_workshop_exists_on_this_port()
    {
        foreach (string path in new[] { "/", "/index.html", "/health", "/api/campaigns", "/api/assistant", "/API/campaigns", "/mcp/../api/campaigns" })
            Assert.Equal(HttpStatusCode.NotFound, (await _outside.GetAsync(path, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _outside.PostAsync("/api/assistant/code", null, Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Nothing_of_this_port_exists_in_the_workshop()
    {
        HttpResponseMessage answer = await _workshop.PostAsJsonAsync("/mcp", new { }, Cancellation);
        Assert.False(answer.IsSuccessStatusCode);
        answer = await _workshop.GetAsync("/.well-known/oauth-authorization-server", Cancellation);
        Assert.NotEqual("application/json", answer.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task The_port_answers_nothing_until_it_has_an_address()
    {
        await SetAddressAsync("");
        Assert.Equal(HttpStatusCode.NotFound, (await _outside.GetAsync("/.well-known/oauth-protected-resource", Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _outside.PostAsJsonAsync("/mcp", new { }, Cancellation)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _workshop.PostAsync("/api/assistant/code", null, Cancellation)).StatusCode);
    }

    [Theory]
    [InlineData("http://mcp.example.org")]
    [InlineData("https://mcp.example.org/mcp")]
    [InlineData("mcp.example.org")]
    [InlineData("https://someone@mcp.example.org")]
    public async Task Refuses_an_address_that_could_not_work(string address) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAddressAsync(address)).StatusCode);

    [Fact]
    public async Task Without_a_token_it_says_where_to_ask()
    {
        HttpResponseMessage answer = await _outside.PostAsJsonAsync("/mcp", new { }, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        string where = Regex.Match(answer.Headers.WwwAuthenticate.ToString(), "resource_metadata=\"([^\"]+)\"").Groups[1].Value;
        JsonNode resource = (await _outside.GetFromJsonAsync<JsonNode>(where, Cancellation))!;
        Assert.Equal($"{atelier.AssistantUrl}/mcp", (string?)resource["resource"]);
        Assert.Equal(atelier.AssistantUrl, (string?)resource["authorization_servers"]![0]);

        _outside.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "made-up");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _outside.PostAsJsonAsync("/mcp", new { }, Cancellation)).StatusCode);
    }

    [Theory]
    [InlineData("https://example.org/callback")]
    [InlineData("https://claude.ai.example.org/api/mcp/auth_callback")]
    [InlineData("https://claude.ai/elsewhere")]
    [InlineData("http://localhost.example.org/callback")]
    [InlineData("http://localhost@example.org/callback")]
    public async Task Only_Claude_or_the_computer_itself_can_be_registered(string redirectUri) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(redirectUri)).StatusCode);

    [Fact]
    public async Task An_application_cannot_change_its_way_back()
    {
        string client = await ClientAsync("https://claude.ai/api/mcp/auth_callback");
        HttpResponseMessage answer = await _outside.GetAsync(Authorize(client, Back), Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        answer = await _outside.GetAsync(Authorize(client + "A", "https://claude.ai/api/mcp/auth_callback"), Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        // A program on a computer comes back on the port it found.
        answer = await _outside.GetAsync(Authorize(await ClientAsync("http://localhost/callback"), Back), Cancellation);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
    }

    [Fact]
    public async Task The_page_shows_the_name_of_the_application_as_plain_text()
    {
        HttpResponseMessage registered = await RegisterAsync(Back, "<script>alert(1)</script>");
        string client = (string)(await registered.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!["client_id"]!;
        string page = await _outside.GetStringAsync(Authorize(client, Back), Cancellation);
        Assert.Contains("&lt;script&gt;", page);
        Assert.DoesNotContain("<script", page);
    }

    [Fact]
    public async Task Pkce_is_not_optional()
    {
        string client = await ClientAsync(Back);
        HttpResponseMessage answer = await _outside.GetAsync(Authorize(client, Back).Replace("S256", "plain"), Cancellation);
        Assert.Contains("error=invalid_request", answer.Headers.Location!.Query);
    }

    [Fact]
    public async Task A_code_opens_once()
    {
        string client = await ClientAsync(Back);
        string code = await NewCodeAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await AnswerAsync(client, "ABCD2345")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await AnswerAsync(client, $" {code.ToLowerInvariant()[..4]}-{code.ToLowerInvariant()[4..]} ")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AnswerAsync(client, code)).StatusCode);
    }

    [Fact]
    public async Task Guessing_burns_the_code()
    {
        string client = await ClientAsync(Back);
        string code = await NewCodeAsync();
        for (int i = 0; i < 10; i++)
            await AnswerAsync(client, "ABCD2345");
        Assert.Equal(HttpStatusCode.Forbidden, (await AnswerAsync(client, code)).StatusCode);
    }

    [Fact]
    public async Task Refusing_needs_no_code()
    {
        HttpResponseMessage answer = await AnswerAsync(await ClientAsync(Back), "", "no");
        Assert.Contains("error=access_denied", answer.Headers.Location!.Query);
        Assert.Contains("state=s%261", answer.Headers.Location!.Query);
    }

    [Fact]
    public async Task Tokens_are_renewed_until_the_access_is_taken_back()
    {
        string client = await ClientAsync(Back);
        string agreed = await AgreeAsync(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await OpenAsync(client, agreed, "another-verifier")).StatusCode);

        // That attempt used it up.
        Assert.Equal(HttpStatusCode.BadRequest, (await OpenAsync(client, agreed, Verifier)).StatusCode);

        JsonNode first = (await (await OpenAsync(client, await AgreeAsync(client), Verifier)).Content.ReadFromJsonAsync<JsonNode>(Cancellation))!;
        Assert.True(await OpensAsync((string)first["access_token"]!));
        Assert.False(await OpensAsync((string)first["refresh_token"]!));

        HttpResponseMessage other = await RenewAsync(await ClientAsync("https://claude.ai/api/mcp/auth_callback"), (string)first["refresh_token"]!);
        Assert.Equal("invalid_grant", (string?)(await other.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!["error"]);

        JsonNode second = (await (await RenewAsync(client, (string)first["refresh_token"]!)).Content.ReadFromJsonAsync<JsonNode>(Cancellation))!;
        Assert.NotEqual((string?)first["refresh_token"], (string?)second["refresh_token"]);
        Assert.True(await OpensAsync((string)second["access_token"]!));

        JsonNode access = Assert.Single((await _workshop.GetFromJsonAsync<JsonNode>("/api/assistant", Cancellation))!["accesses"]!.AsArray())!;
        await _workshop.DeleteAsync($"/api/assistant/accesses/{access["id"]}", Cancellation);
        Assert.False(await OpensAsync((string)second["access_token"]!));
        Assert.Equal(HttpStatusCode.BadRequest, (await RenewAsync(client, (string)second["refresh_token"]!)).StatusCode);
    }

    [Fact]
    public async Task An_assistant_reads_a_whole_campaign()
    {
        string campaign = await NewCampaignAsync();
        JsonNode inn = await CreateAsync(campaign, "lore", new { type = "lieu", name = "L’auberge" });
        JsonNode priest = await CreateAsync(campaign, "lore", new { type = "pnj", name = "Anselme" });
        await SaveAsync(campaign, "lore", priest, ("text", $"Le curé dort à [@L’auberge](fiche:{inn["id"]})."), ("acting", "Parle bas"));
        JsonNode session = await CreateAsync(campaign, "sessions", new { name = "La nuit", position = 1 });
        await CreateAsync(campaign, "scenes", new { name = "Le feu", sessionId = session["id"], position = 1 });
        await CreateAsync(campaign, "scenes", new { name = "Le retour", sessionId = (string?)null, position = 1 });

        await using McpClient assistant = await ConnectAsync();
        Assert.Contains(campaign, await CallAsync(assistant, "list_campaigns"));
        string whole = await CallAsync(assistant, "read_campaign", ("campaignId", campaign));
        int[] order = [.. new[] { "name=\"L’auberge\"", "name=\"Anselme\"", "Parle bas", "name=\"La nuit\"", "name=\"Le feu\"", "name=\"Le retour\"" }
            .Select(text => whole.IndexOf(text, StringComparison.Ordinal))];
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);

        string found = await CallAsync(assistant, "search_campaign", ("campaignId", campaign), ("words", "cure AUBERGE"));
        Assert.Contains((string)priest["id"]!, found);
        Assert.StartsWith("1 found", found);
        Assert.Contains("Parle bas", await CallAsync(assistant, "read_documents", ("campaignId", campaign), ("ids", new[] { (string)priest["id"]! })));
        Assert.Contains("\"traits\"", await CallAsync(assistant, "read_game_system", ("campaignId", campaign)));
        Assert.StartsWith("No team", await CallAsync(assistant, "read_play_journal", ("campaignId", campaign)));
    }

    [Fact]
    public async Task An_assistant_reads_what_a_team_did_in_this_campaign_only()
    {
        string campaign = await NewCampaignAsync();
        object Line(string kind, string text, string? campaignId = null, bool secret = false) =>
            new { id = Guid.NewGuid().ToString("N"), at = "2027-01-01T20:00:00Z", kind, text, who = "Berthe", secret, campaignId };
        HttpResponseMessage sent = await _workshop.PostAsJsonAsync("/api/teams", new
        {
            format = 1,
            team = new
            {
                id = Guid.NewGuid().ToString("N"),
                name = "Les Corbeaux",
                game = "ars-magica",
                updatedAt = "2027-01-01T20:00:00Z",
                characters = new[] { new { name = "Berthe" } },
                campaigns = new Dictionary<string, object> { [campaign] = new { }, ["another"] = new { } },
                journal = new[]
                {
                    Line("game", "Ailleurs", "another"), Line("note", "Une autre histoire"),
                    Line("game", "Ici", campaign), Line("note", "Le curé ment"), Line("note", "Il sait tout", secret: true),
                },
            },
        }, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);

        await using McpClient assistant = await ConnectAsync();
        string journal = await CallAsync(assistant, "read_play_journal", ("campaignId", campaign));
        Assert.Contains("Berthe: Le curé ment", journal);
        Assert.Contains("[secret] Berthe: Il sait tout", journal);
        Assert.DoesNotContain("Une autre histoire", journal);
    }

    [Fact]
    public async Task What_an_assistant_changes_can_be_undone()
    {
        string campaign = await NewCampaignAsync();
        JsonNode entry = await CreateAsync(campaign, "lore", new { type = "pnj", name = "Anselme" });
        entry = await SaveAsync(campaign, "lore", entry, ("text", "Un curé."), ("rolls", "Baratin +3"));
        string id = (string)entry["id"]!;

        await using McpClient assistant = await ConnectAsync();
        await CallAsync(assistant, "update_lore_entry", ("entryId", id), ("version", 2), ("text", "Un curé qui ment."), ("type", "secret"), ("rolls", "Baratin +3"));
        JsonNode changed = Assert.Single(await ListAsync(campaign, "lore"))!;
        Assert.Equal("Un curé qui ment.", (string?)changed["text"]);
        Assert.Equal("secret", (string?)changed["type"]);
        Assert.Equal("Anselme", (string?)changed["name"]);

        // The version it read is no longer the present one.
        Assert.Contains("version 3", await CallAsync(assistant, "update_lore_entry", fails: true, ("entryId", id), ("version", 2), ("text", "Perdu")));

        JsonNode change = Assert.Single(await ListAsync(campaign, "assistant-changes"))!;
        Assert.Equal("Un curé.", (string?)change["before"]!["text"]);
        Assert.Null(change["after"]!["rolls"]);
        Assert.Equal("Testeur", (string?)change["by"]);

        Assert.Equal(HttpStatusCode.NoContent, await UndoAsync(campaign, change));
        JsonNode back = Assert.Single(await ListAsync(campaign, "lore"))!;
        Assert.Equal("Un curé.", (string?)back["text"]);
        Assert.Equal("pnj", (string?)back["type"]);
        Assert.NotNull(Assert.Single(await ListAsync(campaign, "assistant-changes"))!["undoneAt"]);
    }

    [Fact]
    public async Task Undoing_never_erases_what_a_person_wrote_since()
    {
        string campaign = await NewCampaignAsync();
        JsonNode entry = await CreateAsync(campaign, "lore", new { type = "pnj", name = "Anselme" });
        await using McpClient assistant = await ConnectAsync();
        await CallAsync(assistant, "update_lore_entry", ("entryId", (string)entry["id"]!), ("version", 1), ("text", "De l’IA"));
        JsonNode change = Assert.Single(await ListAsync(campaign, "assistant-changes"))!;

        // Another field does not stand in the way.
        JsonNode current = await SaveAsync(campaign, "lore", (await ListAsync(campaign, "lore"))[0]!, ("text", "De moi"), ("acting", "Parle bas"));
        Assert.Equal(HttpStatusCode.Conflict, await UndoAsync(campaign, change));
        await SaveAsync(campaign, "lore", current, ("text", "De l’IA"));
        Assert.Equal(HttpStatusCode.NoContent, await UndoAsync(campaign, change));
        JsonNode back = Assert.Single(await ListAsync(campaign, "lore"))!;
        Assert.Equal("", (string?)back["text"]);
        Assert.Equal("Parle bas", (string?)back["acting"]);
    }

    [Fact]
    public async Task An_assistant_prepares_a_session()
    {
        string campaign = await NewCampaignAsync();
        await CreateAsync(campaign, "sessions", new { name = "La première", position = 4 });
        await using McpClient assistant = await ConnectAsync();
        await CallAsync(assistant, "create_lore_entry", ("campaignId", campaign), ("type", "lieu"), ("name", "La tour"), ("text", "Haute."));
        await CallAsync(assistant, "create_session", ("campaignId", campaign), ("name", "La seconde"), ("shape", "plan"), ("truth", "Tout est faux."));
        JsonNode session = (await ListAsync(campaign, "sessions")).Single(one => (string?)one!["name"] == "La seconde")!;
        Assert.Equal(5, (double)session["position"]!);
        Assert.Equal("plan", (string?)session["shape"]);
        string place = (string)(await ListAsync(campaign, "lore"))[0]!["id"]!;
        await CallAsync(assistant, "create_scene", ("campaignId", campaign), ("sessionId", (string)session["id"]!), ("name", "En haut"), ("loreIds", new[] { place }));
        JsonNode scene = Assert.Single(await ListAsync(campaign, "scenes"))!;
        Assert.Equal(place, (string?)scene["loreIds"]![0]);

        await CallAsync(assistant, "create_scene", fails: true, ("campaignId", campaign), ("name", "Nulle part"), ("sessionId", "made-up"));
        await CallAsync(assistant, "update_scene", fails: true, ("sceneId", (string)scene["id"]!), ("version", 1), ("loreIds", new[] { "made-up" }));
        await CallAsync(assistant, "update_scene", ("sceneId", (string)scene["id"]!), ("version", 1), ("text", "Du vent."));
        await CallAsync(assistant, "update_session", ("sessionId", (string)session["id"]!), ("version", 1), ("intention", "Faire peur."));
        await CallAsync(assistant, "update_campaign", ("campaignId", campaign), ("version", 1), ("text", "Une tour."));

        // The latest first, a created scene goes once its change is undone.
        JsonArray changes = await ListAsync(campaign, "assistant-changes");
        Assert.Equal(["campaign", "session", "scene", "scene", "session", "lore"], changes.Select(change => (string?)change!["kind"]));
        foreach (JsonNode? change in changes)
            Assert.Equal(HttpStatusCode.NoContent, await UndoAsync(campaign, change!));
        Assert.Empty(await ListAsync(campaign, "scenes"));
        Assert.Empty(await ListAsync(campaign, "lore"));
        Assert.Equal("La première", (string?)Assert.Single(await ListAsync(campaign, "sessions"))!["name"]);
    }

    [Fact]
    public async Task An_assistant_cannot_delete()
    {
        await using McpClient assistant = await ConnectAsync();
        IList<McpClientTool> tools = await assistant.ListToolsAsync(cancellationToken: Cancellation);
        Assert.Equal(
            [
                "add_media_from_link", "add_media_to_campaign", "copy_media", "create_ambiance", "create_lore_entry", "create_map", "create_map_item", "create_scene",
                "create_session", "list_campaigns", "move_media", "open_upload_link", "read_campaign", "read_documents", "read_game_system",
                "read_play_journal", "read_upload_link", "replace_media", "search_campaign", "search_media", "update_ambiance", "update_campaign",
                "update_lore_entry", "update_map", "update_map_item", "update_media", "update_scene", "update_session", "view_images",
            ],
            tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, tool => Assert.Equal(!Regex.IsMatch(tool.Name, "^(create|update|add|replace|open|move|copy)_"), tool.ProtocolTool.Annotations?.ReadOnlyHint ?? false));
    }

    [Fact]
    public async Task An_assistant_illustrates_a_campaign_from_links()
    {
        string campaign = await NewCampaignAsync();
        atelier.Internet.Files["/portrait.html"] = Picture(40, 30);
        atelier.Internet.Files["/page.png"] = "<html>Une page autour de l’image</html>"u8.ToArray();
        await using McpClient assistant = await ConnectAsync();

        await CallAsync(assistant, "add_media_from_link", fails: true, ("campaignId", campaign), ("link", "https://files.example.org/page.png"));
        await CallAsync(assistant, "add_media_from_link", fails: true, ("campaignId", campaign), ("link", "http://files.example.org/portrait.html"));
        await CallAsync(assistant, "add_media_from_link", fails: true, ("campaignId", campaign), ("link", "https://files.example.org/absent.png"));
        // The workshop, and whatever else the home holds.
        Assert.Contains("publique", await CallAsync(
            assistant, "add_media_from_link", fails: true, ("campaignId", campaign), ("link", atelier.AssistantUrl.Replace("http://", "https://"))));
        Assert.Empty(await ListAsync(campaign, "media"));

        string added = await CallAsync(
            assistant, "add_media_from_link", ("campaignId", campaign), ("link", "https://files.example.org/portrait.html"), ("name", "Curé v1.2"));
        string id = ShortId(added);
        JsonNode media = Assert.Single(await ListAsync(campaign, "media"))!;
        Assert.Equal("image", (string?)media["kind"]);
        Assert.Equal("images/Curé v1.2.png", (string?)media["path"]);

        string entry = Id(await CallAsync(
            assistant, "create_lore_entry", ("campaignId", campaign), ("type", "pnj"), ("name", "Anselme"), ("imageIds", new[] { id }), ("pawnId", id)));
        JsonNode saved = Assert.Single(await ListAsync(campaign, "lore"))!;
        Assert.Equal((string?)media["id"], (string?)saved["imageIds"]![0]);
        Assert.Equal((string?)media["id"], (string?)saved["pawnId"]);
        Assert.Contains($"pawnId=\"{id}\"", await CallAsync(assistant, "read_documents", ("campaignId", campaign), ("ids", new[] { entry })));

        // Without its picture, no token either.
        await CallAsync(assistant, "update_lore_entry", ("entryId", entry), ("version", 1), ("imageIds", Array.Empty<string>()));
        Assert.Null(Assert.Single(await ListAsync(campaign, "lore"))!["pawnId"]);

        CallToolResult viewed = await assistant.CallToolAsync(
            "view_images", new Dictionary<string, object?> { ["imageIds"] = new[] { id } }, cancellationToken: Cancellation);
        Assert.Equal("image/webp", Assert.Single(viewed.Content.OfType<ImageContentBlock>()).MimeType);

        // A map takes the proportions of its picture.
        string map = Id(await CallAsync(assistant, "create_map", ("campaignId", campaign), ("name", "La crypte"), ("imageId", id), ("columns", 20)));
        Assert.Equal(15, (int)Assert.Single(await ListAsync(campaign, "maps"))!["rows"]!);
        string item = Id(await CallAsync(assistant, "create_map_item", ("campaignId", campaign), ("name", "Autel"), ("shape", new[] { "##" }), ("imageId", id)));
        await CallAsync(assistant, "update_map_item", fails: true, ("itemId", item), ("version", 1), ("shape", new[] { "#", "##" }));
        string scene = Id(await CallAsync(assistant, "create_scene", ("campaignId", campaign), ("name", "En bas"), ("mapId", map), ("imageId", id)));
        await CallAsync(assistant, "update_scene", ("sceneId", scene), ("version", 1), ("imageId", ""));
        saved = Assert.Single(await ListAsync(campaign, "scenes"))!;
        Assert.Null(saved["imageId"]);
        Assert.Equal(map, (string?)saved["mapId"]);
        await CallAsync(assistant, "update_campaign", ("campaignId", campaign), ("version", 1), ("coverId", id));

        foreach (JsonNode? change in await ListAsync(campaign, "assistant-changes"))
            Assert.Equal(HttpStatusCode.NoContent, await UndoAsync(campaign, change!));
        foreach (string kind in new[] { "media", "lore", "maps", "map-items", "scenes" })
            Assert.Empty(await ListAsync(campaign, kind));
        Assert.Contains(id, await CallAsync(assistant, "search_media", ("words", "cure v1.2")));
    }

    [Fact]
    public async Task An_assistant_moves_a_picture_between_the_libraries()
    {
        string campaign = await NewCampaignAsync();
        atelier.Internet.Files["/acuda.png"] = Picture(41, 31);
        await using McpClient assistant = await ConnectAsync();
        string id = ShortId(await CallAsync(
            assistant, "add_media_from_link", ("campaignId", campaign), ("link", "https://files.example.org/acuda.png"), ("name", "Acuda")));
        string entry = Id(await CallAsync(
            assistant, "create_lore_entry", ("campaignId", campaign), ("type", "lieu"), ("name", "L’Acuda"), ("imageIds", new[] { id })));
        Task<string> FindAsync(string shelf) =>
            CallAsync(assistant, "search_media", ("words", "acuda"), ("campaignId", campaign), ("shelf", shelf));
        Assert.Contains(id, await FindAsync("campaign"));
        Assert.Equal("Nothing found.", await FindAsync("common"));

        await CallAsync(assistant, "copy_media", ("campaignId", campaign), ("mediaIds", new[] { id }), ("to", "common"));
        Assert.Contains(id, await FindAsync("common"));
        Assert.Contains(id, await FindAsync("campaign"));
        await CallAsync(
            assistant, "move_media", ("campaignId", campaign), ("mediaIds", new[] { id }), ("from", "common"), ("to", "campaign"));
        Assert.Equal("Nothing found.", await FindAsync("common"));
        Assert.Contains(id, await FindAsync("campaign"));
        await CallAsync(assistant, "move_media", fails: true, ("campaignId", campaign), ("mediaIds", new[] { id }), ("from", "campaign"), ("to", "common:inconnu"));

        // The entry uses it, so it cannot leave.
        string other = await NewCampaignAsync();
        Assert.Contains("still in", await CallAsync(
            assistant, "move_media", ("campaignId", campaign), ("mediaIds", new[] { id }), ("from", "campaign"), ("to", $"campaign:{other}")));
        Assert.Contains(id, await FindAsync("campaign"));
        Assert.Single(await ListAsync(other, "media"));

        // Nothing uses it there.
        await CallAsync(assistant, "move_media", ("campaignId", other), ("mediaIds", new[] { id }), ("from", "campaign"), ("to", "common"));
        Assert.Empty(await ListAsync(other, "media"));
        Assert.Contains(id, await FindAsync("common"));
        foreach (JsonNode? change in (await ListAsync(other, "assistant-changes")).Take(2))
            Assert.Equal(HttpStatusCode.NoContent, await UndoAsync(other, change!));
        Assert.Single(await ListAsync(other, "media"));
        Assert.Equal("Nothing found.", await FindAsync("common"));
        Assert.Contains($"imageIds=\"{id}\"", await CallAsync(assistant, "read_documents", ("campaignId", campaign), ("ids", new[] { entry })));
    }

    [Fact]
    public async Task An_assistant_builds_an_ambiance_and_changes_its_sounds()
    {
        string campaign = await NewCampaignAsync();
        foreach (string name in new[] { "complainte", "bise", "grelot", "glas" })
            atelier.Internet.Files[$"/{name}.ogg"] = [.. "OggS"u8, .. Encoding.UTF8.GetBytes($"un son de {name}")];
        await using McpClient assistant = await ConnectAsync();
        async Task<string> AddAsync(string name, string kind) => ShortId(await CallAsync(
            assistant, "add_media_from_link", ("campaignId", campaign), ("link", $"https://files.example.org/{name}.ogg"), ("sound", kind)));
        string theme = await AddAsync("complainte", "musique");
        string wind = await AddAsync("bise", "fond");
        string bell = await AddAsync("grelot", "effet");
        string knell = await AddAsync("glas", "musique");

        string ambiance = Id(await CallAsync(
            assistant, "create_ambiance", ("campaignId", campaign), ("name", "Nuit"),
            ("music", new { mode = "jouer", mediaId = theme, volume = 40 }),
            ("backgrounds", new[] { new { mediaId = wind, volume = 20 } }),
            ("effectIds", new[] { bell }),
            ("light", new { color = "#ff8800", power = 50, movement = "bougie" })));
        JsonNode saved = Assert.Single(await ListAsync(campaign, "ambiances"))!;
        Assert.StartsWith(theme, (string?)saved["music"]!["mediaId"]);
        Assert.StartsWith(wind, (string?)saved["backgrounds"]![0]!["mediaId"]);
        Assert.Equal("bougie", (string?)saved["light"]!["movement"]);
        Assert.Contains($"\"mediaId\":\"{wind}\",\"volume\":20", await CallAsync(assistant, "read_campaign", ("campaignId", campaign)));

        await CallAsync(assistant, "update_ambiance", fails: true, ("ambianceId", ambiance), ("version", 1), ("light", new { color = "orange", power = 50 }));
        await CallAsync(assistant, "update_ambiance", ("ambianceId", ambiance), ("version", 1), ("withoutLight", true), ("general", true));

        // A bell is not a piece of music, until someone says so.
        Assert.Contains("effet", await CallAsync(assistant, "replace_media", fails: true, ("campaignId", campaign), ("formerId", bell), ("newId", knell)));
        string report = await CallAsync(assistant, "update_media", ("campaignId", campaign), ("edits", new object[]
        {
            new { id = knell, version = 1, kind = "effet", name = "Le glas", tags = new[] { "mort", " église " } },
            new { id = bell, version = 1, kind = "image" },
        }));
        Assert.Contains("Le glas", report);
        Assert.Contains("cannot become", report);
        Assert.Contains(knell, await CallAsync(assistant, "search_media", ("words", "eglise glas"), ("campaignId", campaign)));
        Assert.DoesNotContain(knell, await CallAsync(assistant, "search_media", ("campaignId", campaign), ("withoutTags", true)));

        await CallAsync(assistant, "replace_media", ("campaignId", campaign), ("formerId", bell), ("newId", knell));
        saved = Assert.Single(await ListAsync(campaign, "ambiances"))!;
        Assert.StartsWith(knell, (string?)Assert.Single(saved["effectIds"]!.AsArray()));
        Assert.StartsWith(theme, (string?)saved["music"]!["mediaId"]);

        JsonArray changes = await ListAsync(campaign, "assistant-changes");
        Assert.Equal(["ambiance", "media", "ambiance", "ambiance", "media", "media", "media", "media"], changes.Select(change => (string?)change!["kind"]));
        foreach (JsonNode? change in changes.Take(3))
            Assert.Equal(HttpStatusCode.NoContent, await UndoAsync(campaign, change!));
        saved = Assert.Single(await ListAsync(campaign, "ambiances"))!;
        Assert.StartsWith(bell, (string?)saved["effectIds"]![0]);
        Assert.Equal("#ff8800", (string?)saved["light"]!["color"]);
        Assert.Equal("Nothing found.", await CallAsync(assistant, "search_media", ("words", "eglise glas"), ("campaignId", campaign)));
        Assert.Contains("name=\"Glas\"", await CallAsync(assistant, "search_media", ("words", "glas"), ("campaignId", campaign)));
    }

    [Fact]
    public async Task Files_arrive_through_an_upload_link()
    {
        string campaign = await NewCampaignAsync();
        McpClient assistant = await ConnectAsync();
        string answer = await CallAsync(assistant, "open_upload_link", ("campaignId", campaign), ("sound", "effet"));
        string link = answer.Split('\n')[0].Trim();
        Assert.StartsWith($"{atelier.AssistantUrl}/upload/", link);
        Assert.StartsWith("Nothing", await CallAsync(assistant, "read_upload_link", ("link", link)));

        HttpResponseMessage page = await _outside.GetAsync(link, Cancellation);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("script-src 'nonce-", page.Headers.GetValues("Content-Security-Policy").Single());

        // More than any other call may carry.
        byte[] sound = [.. "fLaC"u8, .. new byte[3_000_000]];
        Assert.Equal(HttpStatusCode.OK, (await SendAsync($"{link}/porte%20qui%20claque.flac", sound)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync($"{link}/..%2F..%2Fcure.jpg", Picture(7, 5))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync($"{link}/programme.png", "MZ un programme"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync($"{atelier.AssistantUrl}/upload/made-up/cure.png", Picture(7, 5))).StatusCode);

        string received = await CallAsync(assistant, "read_upload_link", ("link", link));
        Assert.Contains("effets/porte qui claque.flac", received);
        Assert.Contains("images/cure.png", received);
        Assert.Equal(2, (await ListAsync(campaign, "media")).Count);
        await assistant.DisposeAsync();

        // Taking back the access closes what it had opened.
        JsonNode access = Assert.Single((await _workshop.GetFromJsonAsync<JsonNode>("/api/assistant", Cancellation))!["accesses"]!.AsArray())!;
        await _workshop.DeleteAsync($"/api/assistant/accesses/{access["id"]}", Cancellation);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync($"{link}/encore.png", Picture(8, 5))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _outside.GetAsync(link, Cancellation)).StatusCode);
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.31.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    public void Only_public_addresses_are_fetched(string address, bool isPublic) =>
        Assert.Equal(isPublic, MediaDownloader.IsPublic(IPAddress.Parse(address)));

    private static byte[] Picture(int width, int height)
    {
        using SKBitmap bitmap = new(width, height);
        bitmap.Erase(new SKColor((uint)Random.Shared.Next() | 0xFF000000));
        using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private Task<HttpResponseMessage> SendAsync(string address, byte[] file) => _outside.PutAsync(address, new ByteArrayContent(file), Cancellation);

    private static string ShortId(string answer) => Regex.Match(answer, "<media id=\"([0-9a-f]{12})\"").Groups[1].Value;

    private static string Id(string answer) => Regex.Match(answer, @"\(id ([\w-]+)\)").Groups[1].Value;

    /// <summary>Comes in as Claude does: registration, page with the code, tokens.</summary>
    private Task<McpClient> ConnectAsync() => McpClient.CreateAsync(
        new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri($"{atelier.AssistantUrl}/mcp"),
            OAuth = new ClientOAuthOptions
            {
                RedirectUri = new Uri(Back),
                DynamicClientRegistration = new DynamicClientRegistrationOptions { ClientName = "Testeur" },
                AuthorizationCallbackHandler = async (context, cancellation) =>
                {
                    Dictionary<string, string> fields = Fields(context.AuthorizationUri.Query);
                    fields["code"] = await NewCodeAsync();
                    HttpResponseMessage answer = await _outside.PostAsync("/authorize", new FormUrlEncodedContent(fields), cancellation);
                    Dictionary<string, string> back = Fields(answer.Headers.Location!.Query);
                    return new AuthorizationResult { Code = back["code"], State = back.GetValueOrDefault("state") };
                },
            },
        }),
        cancellationToken: Cancellation);

    private static Task<string> CallAsync(McpClient assistant, string tool, params (string Name, object Value)[] arguments) =>
        CallAsync(assistant, tool, fails: false, arguments);

    private static async Task<string> CallAsync(McpClient assistant, string tool, bool fails, params (string Name, object Value)[] arguments)
    {
        CallToolResult result = await assistant.CallToolAsync(
            tool, arguments.ToDictionary(one => one.Name, one => (object?)one.Value), cancellationToken: Cancellation);
        string text = string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        Assert.True((result.IsError ?? false) == fails, text);
        return text;
    }

    private static Dictionary<string, string> Fields(string query)
    {
        System.Collections.Specialized.NameValueCollection fields = HttpUtility.ParseQueryString(query);
        return fields.AllKeys.ToDictionary(key => key!, key => fields[key]!);
    }

    private static string Authorize(string client, string redirectUri) => "/authorize?" + string.Join('&', Asked(client, redirectUri)
        .Select(field => $"{field.Key}={Uri.EscapeDataString(field.Value)}"));

    private static Dictionary<string, string> Asked(string client, string redirectUri) => new()
    {
        ["client_id"] = client,
        ["redirect_uri"] = redirectUri,
        ["response_type"] = "code",
        ["code_challenge"] = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
        ["code_challenge_method"] = "S256",
        ["state"] = "s&1",
    };

    private Task<HttpResponseMessage> RegisterAsync(string redirectUri, string name = "Testeur") => _outside.PostAsJsonAsync(
        "/register", new { client_name = name, redirect_uris = new[] { redirectUri } }, Cancellation);

    private async Task<string> ClientAsync(string redirectUri) =>
        (string)(await (await RegisterAsync(redirectUri)).Content.ReadFromJsonAsync<JsonNode>(Cancellation))!["client_id"]!;

    private async Task<string> NewCodeAsync() =>
        (string)(await (await _workshop.PostAsync("/api/assistant/code", null, Cancellation)).Content.ReadFromJsonAsync<JsonNode>(Cancellation))!["code"]!;

    private Task<HttpResponseMessage> AnswerAsync(string client, string code, string answer = "yes")
    {
        Dictionary<string, string> fields = Asked(client, Back);
        fields["code"] = code;
        fields["answer"] = answer;
        return _outside.PostAsync("/authorize", new FormUrlEncodedContent(fields), Cancellation);
    }

    private async Task<string> AgreeAsync(string client) =>
        Fields((await AnswerAsync(client, await NewCodeAsync())).Headers.Location!.Query)["code"];

    private Task<HttpResponseMessage> OpenAsync(string client, string code, string verifier) => _outside.PostAsync("/token", new FormUrlEncodedContent(
        new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = client, ["code"] = code, ["redirect_uri"] = Back, ["code_verifier"] = verifier,
        }), Cancellation);

    private Task<HttpResponseMessage> RenewAsync(string client, string refresh) => _outside.PostAsync("/token", new FormUrlEncodedContent(
        new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["client_id"] = client, ["refresh_token"] = refresh }), Cancellation);

    private async Task<bool> OpensAsync(string token)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/mcp") { Content = JsonContent.Create(new { }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await _outside.SendAsync(request, Cancellation)).StatusCode != HttpStatusCode.Unauthorized;
    }

    private Task<HttpResponseMessage> PutAddressAsync(string address) =>
        _workshop.PutAsJsonAsync("/api/assistant/address", new { address }, Cancellation);

    private async Task SetAddressAsync(string address) => (await PutAddressAsync(address)).EnsureSuccessStatusCode();

    private async Task<string> NewCampaignAsync()
    {
        HttpResponseMessage created = await _workshop.PostAsJsonAsync("/api/campaigns", new { name = "Essai", game = "ars-magica" }, Cancellation);
        return (string)(await created.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!["id"]!;
    }

    private async Task<JsonNode> CreateAsync(string campaign, string kind, object content)
    {
        HttpResponseMessage created = await _workshop.PostAsJsonAsync($"/api/campaigns/{campaign}/{kind}", content, Cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!;
    }

    private async Task<JsonNode> SaveAsync(string campaign, string kind, JsonNode document, params (string Name, string Value)[] changes)
    {
        foreach ((string name, string value) in changes)
            document[name] = value;
        HttpResponseMessage saved = await _workshop.PutAsJsonAsync($"/api/campaigns/{campaign}/{kind}/{document["id"]}", document, Cancellation);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        return (await saved.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!;
    }

    private async Task<JsonArray> ListAsync(string campaign, string kind) =>
        (await _workshop.GetFromJsonAsync<JsonArray>($"/api/campaigns/{campaign}/{kind}", Cancellation))!;

    private async Task<HttpStatusCode> UndoAsync(string campaign, JsonNode change) =>
        (await _workshop.PutAsync($"/api/campaigns/{campaign}/assistant-changes/{change["id"]}/undo", null, Cancellation)).StatusCode;
}
