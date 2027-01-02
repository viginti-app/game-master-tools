using System.Security.Cryptography;
using Atelier.Server.Library;
using Microsoft.AspNetCore.Http.Features;

namespace Atelier.Server.Assistant;

/// <summary>Takes the files sent to an upload link, by a program or from the page that the link opens.</summary>
public static class UploadPage
{
    private const string Path = "/upload";

    private const string Script = """
        const files = document.querySelector('input'), list = document.querySelector('ul'), texts = document.querySelector('main').dataset;
        files.addEventListener('change', async () => {
          const chosen = [...files.files];
          files.disabled = true;
          for (const file of chosen) {
            const line = list.appendChild(document.createElement('li'));
            line.textContent = `${file.name} : ${texts.sending}`;
            try {
              const answer = await fetch(`${location.pathname}/${encodeURIComponent(file.name)}`, { method: 'PUT', body: file });
              line.textContent = `${file.name} : ${answer.ok ? texts.done : (await answer.json()).error}`;
            } catch {
              line.textContent = `${file.name} : ${texts.failed}`;
            }
          }
          files.value = '';
          files.disabled = false;
        });
        """;

    public static string AddressOf(string site, string key) => $"{site}{Path}/{key}";

    /// <summary>The key of a link, given whole or not.</summary>
    public static string KeyOf(string link) => link.TrimEnd('/').Split('/')[^1];

    public static void MapUploads(this IEndpointRouteBuilder routes)
    {
        routes.MapGet($"{Path}/{{key}}", async (string key, HttpContext http, UploadLinks links, AssistantDoor door) =>
        {
            if (await OpenAsync(key, links, door, http.RequestAborted) is null)
            {
                return ConsentPage.Page(http, null, StatusCodes.Status404NotFound, $"""
                    <h1>{ConsentPage.Encode(Texts.Say($"Ce lien ne sert plus."))}</h1>
                    <p>{ConsentPage.Encode(Texts.Say($"Demandes-en un nouveau à l’IA."))}</p>
                    """);
            }
            string nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            string Data(string name, string text) => $"data-{name}=\"{ConsentPage.Encode(text)}\"";
            return ConsentPage.Page(
                http, null, StatusCodes.Status200OK, $"""
                <h1>{ConsentPage.Encode(Texts.Say($"Envoyer des images et des sons"))}</h1>
                <p>{ConsentPage.Encode(Texts.Say($"Ils iront dans la bibliothèque de la campagne. Reviens ensuite le dire à l’IA."))}</p>
                <label>{ConsentPage.Encode(Texts.Say($"Choisir les fichiers"))}
                <input type="file" multiple accept="image/*,audio/*"></label>
                <ul aria-live="polite"></ul>
                <script nonce="{nonce}">{Script}</script>
                """,
                attributes: string.Join(' ',
                    Data("sending", Texts.Say($"envoi…")), Data("done", Texts.Say($"envoyé")), Data("failed", Texts.Say($"l’envoi a été coupé"))),
                nonce: nonce);
        }).AllowAnonymous();

        // The file is the whole body.
        routes.MapPut($"{Path}/{{key}}/{{fileName}}", async (
            string key, string fileName, HttpContext http, UploadLinks links, AssistantDoor door, MediaIntake intake, AssistantHistory history) =>
        {
            if (await OpenAsync(key, links, door, http.RequestAborted) is not { } link || !link.Try())
                return Results.Json(new { error = Texts.Say($"Ce lien ne sert plus.") }, statusCode: StatusCodes.Status404NotFound);
            // The size is checked on the way, to answer with a reason.
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = null;
            (Media? media, string? refusal) = await intake.ReceiveUnknownAsync(
                http.Request.Body, fileName, link.Sound, MediaDownloader.MaxSize, http.RequestAborted);
            if (media is null)
                return Results.Json(new { error = refusal }, statusCode: StatusCodes.Status400BadRequest);
            await history.TakeMediaAsync(link.CampaignId, media, link.By, http.RequestAborted);
            link.Received.Enqueue(media);
            return Results.Json(new { id = MediaText.ShortId(media.Id), name = media.Name });
        }).AllowAnonymous();
    }

    private static async Task<UploadLink?> OpenAsync(string key, UploadLinks links, AssistantDoor door, CancellationToken cancellation) =>
        links.Find(key) is { IsOpen: true } link && await door.IsKnownAsync(link.AccessId, cancellation) ? link : null;
}
