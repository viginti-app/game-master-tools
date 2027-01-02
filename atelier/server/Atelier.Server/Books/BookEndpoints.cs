using Atelier.Server.Data;
using Atelier.Server.Library;
using Atelier.Server.Systems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using MongoDB.Driver;

namespace Atelier.Server.Books;

public sealed record BookChanges(int Version, string Name, BookKind Kind, bool VisibleToPlayers);

public static class BookEndpoints
{
    private static readonly FilterDefinition<Book> Everything = Builders<Book>.Filter.Empty;

    public static void MapBooks(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/api/books");

        group.MapGet("/", async (AtelierDatabase database, LibraryFolder folder, CancellationToken cancellation) =>
        {
            List<Book> books = await database.Books.ListAsync(Everything, cancellation);
            foreach (Book book in books)
                book.Missing = !File.Exists(folder.FullPath(book.Path));
            return books;
        });

        // The file is the whole body: a form would be copied to a temporary folder first.
        group.MapPut("/files/{game}/{fileName}", async (
            string game, string fileName, HttpRequest request, SystemCatalog systems, BookIntake intake, CancellationToken cancellation) =>
        {
            string name = FileConventions.CleanFileName(fileName);
            if (!Path.GetExtension(name).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(Texts.Say($"Ce fichier n’est pas un PDF."));
            if (await systems.FindAsync(game, cancellation) is null)
                return Results.BadRequest(Texts.Say($"Ce jeu n’existe pas."));
            return await intake.ReceiveAsync(request.Body, game, name, cancellation);
        }).WithMetadata(new DisableRequestSizeLimitAttribute());

        group.MapPut("/{id}", async (string id, BookChanges input, AtelierDatabase database, CancellationToken cancellation) =>
        {
            if (TextRules.Check(input.Name) is { } refusal)
                return Results.BadRequest(refusal);
            UpdateDefinition<Book> changes = Builders<Book>.Update
                .Set(book => book.Name, input.Name.Trim())
                .Set(book => book.Kind, input.Kind)
                .Set(book => book.VisibleToPlayers, input.VisibleToPlayers);
            return (await database.Books.UpdateAsync(Everything, id, input.Version, changes, cancellation)).ToHttp();
        });

        // The file stays in the library, as for the images and the sounds.
        group.MapDelete("/{id}", async (string id, AtelierDatabase database, CancellationToken cancellation) =>
            await database.Books.DeleteAsync(Everything, id, cancellation) ? Results.NoContent() : Results.NotFound());

        group.MapPut("/{id}/restore", async (string id, AtelierDatabase database, CancellationToken cancellation) =>
            await database.Books.RestoreAsync(Everything, id, cancellation) is { } book ? Results.Ok(book) : Results.NotFound());

        // Ranges let the browser show a page before it has the whole book.
        group.MapGet("/{id}/file", async (string id, AtelierDatabase database, LibraryFolder folder, HttpContext http) =>
        {
            if (await database.Books.FindAsync(id, http.RequestAborted) is not { } book || !File.Exists(folder.FullPath(book.Path)))
                return Results.NotFound();
            ContentDispositionHeaderValue opened = new("inline");
            opened.SetHttpFileName($"{book.Name}.pdf");
            http.Response.Headers.ContentDisposition = opened.ToString();
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(folder.FullPath(book.Path), "application/pdf", enableRangeProcessing: true);
        });
    }
}
