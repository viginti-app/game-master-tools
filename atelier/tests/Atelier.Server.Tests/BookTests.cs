using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Atelier.Server.Tests;

// The library is unplugged by one of its tests.
[Collection("Library")]
public sealed class BookTests(AtelierFixture atelier)
{
    private readonly HttpClient _client = atelier.Client;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_book_is_described_then_opened_from_the_middle()
    {
        byte[] pdf = Pdf("described", pages: 30, lines: 10);
        JsonNode book = await ReadAsync(await SendAsync("cthulhu", "mon_livre de base.PDF", pdf));
        Assert.Equal("Mon livre de base", (string?)book["name"]);
        Assert.Equal("livres/cthulhu/mon_livre de base.PDF", (string?)book["path"]);
        Assert.Equal(30, (int)book["pages"]!);
        Assert.True((bool)book["searchable"]!);
        Assert.False((bool)book["visibleToPlayers"]!);

        using HttpRequestMessage request = new(HttpMethod.Get, $"/api/books/{book["id"]}/file");
        request.Headers.Range = new RangeHeaderValue(1, 3);
        HttpResponseMessage part = await _client.SendAsync(request, Cancellation);
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal("PDF", await part.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal("application/pdf", part.Content.Headers.ContentType!.MediaType);
        Assert.Equal("inline", part.Content.Headers.ContentDisposition!.DispositionType);
    }

    [Fact]
    public async Task Pages_with_hardly_any_text_are_taken_for_a_scan() =>
        Assert.False((bool)(await ReadAsync(await SendAsync("cthulhu", "scan.pdf", Pdf("scan", pages: 3, lines: 1))))["searchable"]!);

    [Fact]
    public async Task The_same_file_is_one_book_for_each_game_and_one_file_for_all()
    {
        byte[] pdf = Pdf("shared", pages: 1, lines: 10);
        JsonNode first = await ReadAsync(await SendAsync("shadowrun", "commun.pdf", pdf));
        JsonNode again = await ReadAsync(await SendAsync("shadowrun", "autre nom.pdf", pdf));
        Assert.Equal((string?)first["id"], (string?)again["id"]);
        JsonNode other = await ReadAsync(await SendAsync("shadowrun-anarchy", "commun.pdf", pdf));
        Assert.NotEqual((string?)first["id"], (string?)other["id"]);
        Assert.Equal((string?)first["path"], (string?)other["path"]);
        Assert.Empty(Directory.GetFiles(Path.Combine(atelier.LibraryRoot, "livres"), ".envoi-*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
    }

    [Fact]
    public async Task A_removed_book_comes_back_as_it_was_even_if_its_file_is_gone()
    {
        byte[] pdf = Pdf("removed", pages: 1, lines: 10);
        JsonNode book = await ReadAsync(await SendAsync("ars-magica", "livre.pdf", pdf));
        book["name"] = "Le livre";
        book["kind"] = "companion";
        book["visibleToPlayers"] = true;
        await ReadAsync(await _client.PutAsJsonAsync($"/api/books/{book["id"]}", book, Cancellation));
        Assert.Equal(HttpStatusCode.Conflict, (await _client.PutAsJsonAsync($"/api/books/{book["id"]}", book, Cancellation)).StatusCode);

        string file = Path.Combine(atelier.LibraryRoot, (string)book["path"]!);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/books/{book["id"]}", Cancellation)).StatusCode);
        Assert.True(File.Exists(file));
        Assert.Null(await FindAsync(book));

        File.Delete(file);
        await ReadAsync(await SendAsync("ars-magica", "retour.pdf", pdf));
        JsonNode back = (await FindAsync(book))!;
        Assert.Equal(("Le livre", "companion", true, false), ((string?)back["name"], (string?)back["kind"], (bool)back["visibleToPlayers"]!, (bool)back["missing"]!));
        Assert.Equal("livres/ars-magica/retour.pdf", (string?)back["path"]);

        File.Delete(Path.Combine(atelier.LibraryRoot, (string)back["path"]!));
        Assert.True((bool)(await FindAsync(book))!["missing"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/books/{book["id"]}/file", Cancellation)).StatusCode);
    }

    [Fact]
    public async Task Only_pdfs_of_known_games_are_taken()
    {
        byte[] pdf = Pdf("refused", pages: 1, lines: 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("cthulhu", "page.html", pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("cthulhu", "faux.pdf", "<html>"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync("inconnu", "livre.pdf", pdf)).StatusCode);
        // Damaged, but a browser may still show it.
        JsonNode damaged = await ReadAsync(await SendAsync("cthulhu", "abime.pdf", "%PDF-1.7 rien"u8.ToArray()));
        Assert.Null(damaged["pages"]);
    }

    private Task<HttpResponseMessage> SendAsync(string game, string name, byte[] content) =>
        _client.PutAsync($"/api/books/files/{Uri.EscapeDataString(game)}/{Uri.EscapeDataString(name)}", new ByteArrayContent(content), Cancellation);

    private async Task<JsonNode?> FindAsync(JsonNode book) =>
        (await _client.GetFromJsonAsync<JsonArray>("/api/books", Cancellation))!.FirstOrDefault(other => (string?)other!["id"] == (string?)book["id"]);

    /// <summary>Made here: no page of a real book goes into the repository.</summary>
    private static byte[] Pdf(string text, int pages, int lines)
    {
        PdfDocumentBuilder builder = new();
        PdfDocumentBuilder.AddedFont font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (int page = 0; page < pages; page++)
        {
            PdfPageBuilder added = builder.AddPage(PageSize.A4);
            for (int line = 0; line < lines; line++)
                added.AddText($"{text}: an invented line of words, number {line}", 12, new PdfPoint(50, 700 - (20 * line)), font);
        }
        return builder.Build();
    }

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage answer)
    {
        Assert.True(answer.IsSuccessStatusCode, $"{answer.StatusCode} {await answer.Content.ReadAsStringAsync(Cancellation)}");
        return (await answer.Content.ReadFromJsonAsync<JsonNode>(Cancellation))!;
    }
}
