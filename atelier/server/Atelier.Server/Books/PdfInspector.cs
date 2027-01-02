using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace Atelier.Server.Books;

public sealed record PdfDescription(int? Pages, bool Searchable);

/// <summary>Tells how many pages a PDF has, and whether they hold text or only pictures of it.</summary>
public static class PdfInspector
{
    /// <summary>Enough to tell, without reading a whole book.</summary>
    private const int Samples = 12;

    /// <summary>More than the number of the page and the name of the buyer, which shops add to scans too.</summary>
    private const int LettersOfText = 200;

    /// <returns>Null when it takes a password.</returns>
    public static PdfDescription? Describe(string path, ILogger logger)
    {
        int? pages = null;
        try
        {
            // From a stream: given a path, the library would load the whole file in memory.
            using FileStream file = File.OpenRead(path);
            using PdfDocument document = PdfDocument.Open(file);
            pages = document.NumberOfPages;
            int[] sample = [.. Enumerable.Range(0, Samples).Select(i => 1 + (int)((long)i * document.NumberOfPages / Samples)).Distinct()];
            // Books have pages of pictures: a third with text is a book with text.
            return new(pages, sample.Count(number => HasText(document, number)) * 3 >= sample.Length);
        }
        catch (PdfDocumentEncryptedException)
        {
            return null;
        }
        // A damaged file makes the library fail in many ways, and browsers often open it all the same.
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            logger.LogWarning("PDF lu en partie seulement : {Reason}", error.Message);
            return new(pages, false);
        }
    }

    private static bool HasText(PdfDocument document, int number)
    {
        try
        {
            return document.GetPage(number).Letters.Count(letter => !string.IsNullOrWhiteSpace(letter.Value)) >= LettersOfText;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return false;
        }
    }
}
