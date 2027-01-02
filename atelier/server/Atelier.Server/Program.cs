using Atelier.Server;
using Atelier.Server.Ambiances;
using Atelier.Server.Assistant;
using Atelier.Server.Books;
using Atelier.Server.Campaigns;
using Atelier.Server.Data;
using Atelier.Server.Exchange;
using Atelier.Server.Library;
using Atelier.Server.Lore;
using Atelier.Server.Maps;
using Atelier.Server.Sessions;
using Atelier.Server.Systems;
using Atelier.Server.Teams;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<AtelierDatabase>();
builder.Services.AddSingleton<MediaCatalog>();
builder.Services.AddSingleton<LibraryFolder>();
builder.Services.AddSingleton<MediaTransfers>();
builder.Services.AddSingleton<MediaIntake>();
builder.Services.AddSingleton(_ => MediaDownloader.PublicOnly());
builder.Services.AddSingleton<MediaDownloader>();
builder.Services.AddSingleton<Thumbnails>();
builder.Services.AddSingleton<LibraryReader>();
builder.Services.AddSingleton<SystemCatalog>();
builder.Services.AddSingleton<BookIntake>();
builder.Services.AddSingleton<CampaignExporter>();
builder.Services.AddSingleton<CampaignImporter>();
builder.Services.AddSingleton<AssistantDoor>();
builder.Services.AddSingleton<AssistantHistory>();
builder.Services.AddSingleton<AssistantSite>();
builder.Services.AddHostedService(services => services.GetRequiredService<AssistantSite>());
builder.Services.AddHostedService(services => services.GetRequiredService<LibraryReader>());
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.RespectNullableAnnotations = true;
    options.SerializerOptions.RespectRequiredConstructorParameters = true;
});

WebApplication app = builder.Build();
await app.Services.GetRequiredService<AtelierDatabase>().CreateIndexesAsync();
await app.Services.GetRequiredService<AtelierDatabase>().RenameGamesAsync();

Viginti.Rules.Texts.IsEnglish = () => Texts.IsEnglish;

// The page asks for the language chosen by the person.
app.UseRequestLocalization(Texts.Languages);
// A page names its own scripts: kept by the browser, it would bring back the look of an older version.
StaticFileOptions pages = new()
{
    OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
        file.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
};
app.UseDefaultFiles();
app.UseStaticFiles(pages);
app.MapCampaigns();
app.MapLore();
app.MapMedias();
app.MapCampaignMedias();
app.MapAmbiances();
app.MapSessions();
app.MapMaps();
app.MapMapItems();
app.MapSystems();
app.MapBooks();
app.MapTeams();
app.MapExchange();
app.MapAssistant();
app.MapGet("/health", async (AtelierDatabase database, CancellationToken cancellation) =>
{
    await database.PingAsync(cancellation);
    return Results.Text("ok");
});
app.MapFallback("/api/{**path}", () => Results.NotFound());
app.MapFallbackToFile("index.html", pages);
app.Run();

public partial class Program;
