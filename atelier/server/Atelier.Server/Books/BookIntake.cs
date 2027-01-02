using Atelier.Server.Data;
using Atelier.Server.Library;
using MongoDB.Driver;

namespace Atelier.Server.Books;

/// <summary>Puts new books in the library, in a folder for each game.</summary>
public sealed class BookIntake(AtelierDatabase database, LibraryFolder folder, ILogger<BookIntake> logger)
{
    private static readonly FilterDefinitionBuilder<Book> Filter = Builders<Book>.Filter;

    /// <summary>The same file sent twice for a game stays a single book, and brings a removed one back.</summary>
    /// <param name="name">A clean file name, with its extension.</param>
    public async Task<IResult> ReceiveAsync(Stream body, string game, string name, CancellationToken cancellation)
    {
        string target = $"livres/{game}";
        string? temporary = null;
        try
        {
            // Creating a missing root would fill the server's disk while the NAS is off.
            if (!Directory.Exists(folder.Root))
                return Results.Problem(Texts.Say($"Le dossier de la bibliothèque est introuvable."), statusCode: StatusCodes.Status507InsufficientStorage);
            (temporary, string hash) = await folder.ReceiveAsync(body, target, cancellation);
            if (!await IsPdfAsync(temporary, cancellation))
                return Results.BadRequest(Texts.Say($"Ce fichier n’est pas un PDF."));

            List<Book> copies = await database.BookDocuments.Find(Filter.Eq(book => book.Hash, hash)).ToListAsync(cancellation);
            string? kept = copies.Select(book => book.Path).FirstOrDefault(path => File.Exists(folder.FullPath(path)));
            if (copies.Find(book => book.Game == game) is { } known)
            {
                // Before its path, which only changes on a book that is there.
                if (known.DeletedAt is not null)
                    await database.Books.RestoreAsync(FilterDefinition<Book>.Empty, known.Id, cancellation);
                if (known.Path != kept)
                    await database.Books.PatchAsync(
                        known.Id, Builders<Book>.Update.Set(book => book.Path, kept ?? folder.Keep(temporary, target, name).Path), cancellation);
                return Results.Ok(await database.Books.FindAsync(known.Id, cancellation));
            }

            if (await Task.Run(() => PdfInspector.Describe(temporary, logger), cancellation) is not { } description)
                return Results.BadRequest(Texts.Say($"Ce PDF est protégé par un mot de passe. Retire-le, puis renvoie le fichier."));
            long size = new FileInfo(temporary).Length;
            bool first = await database.Books.CountAsync(Filter.Eq(book => book.Game, game), cancellation) == 0;
            Book added = new()
            {
                Game = game,
                Name = FileConventions.TitleOf(name),
                Kind = first ? BookKind.Rules : BookKind.Companion,
                Pages = description.Pages,
                Searchable = description.Searchable,
                Size = size,
                Path = kept ?? folder.Keep(temporary, target, name).Path,
                Hash = hash,
            };
            await database.Books.InsertAsync(added, cancellation);
            return Results.Ok(added);
        }
        catch (Exception error) when (error is (IOException or UnauthorizedAccessException) and not BadHttpRequestException)
        {
            logger.LogWarning("Envoi de {Name} refusé : {Reason}", name, error.Message);
            return Results.Problem(Texts.Say($"Impossible d’écrire dans le dossier de la bibliothèque."), statusCode: StatusCodes.Status507InsufficientStorage);
        }
        finally
        {
            if (temporary is not null)
                File.Delete(temporary);
        }
    }

    /// <summary>The mark may come after a few stray bytes, which readers accept.</summary>
    private static async Task<bool> IsPdfAsync(string path, CancellationToken cancellation)
    {
        byte[] start = new byte[1024];
        await using FileStream file = File.OpenRead(path);
        int length = await file.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellation);
        return start.AsSpan(0, length).IndexOf("%PDF-"u8) >= 0;
    }
}
