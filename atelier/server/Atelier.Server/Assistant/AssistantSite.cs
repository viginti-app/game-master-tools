using System.Security.Claims;
using Atelier.Server.Data;
using Atelier.Server.Library;
using Atelier.Server.Systems;
using Microsoft.AspNetCore.Authorization;

namespace Atelier.Server.Assistant;

/// <summary>
/// What the assistants reach, on a port of its own, the only one meant for the Internet. It is a separate web
/// application: the pages and the addresses of the workshop do not exist there, whatever is asked.
/// </summary>
public sealed class AssistantSite(IServiceProvider workshop, IConfiguration configuration) : IHostedService
{
    private const int MaxBody = 2_000_000;

    private WebApplication? _site;

    /// <summary>Where it listens, once started.</summary>
    public ICollection<string> Urls => _site!.Urls;

    public async Task StartAsync(CancellationToken cancellation)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(configuration["Assistant:Urls"]!);
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = MaxBody;
            options.AddServerHeader = false;
        });
        builder.Services.AddSingleton(workshop.GetRequiredService<AtelierDatabase>());
        builder.Services.AddSingleton(workshop.GetRequiredService<SystemCatalog>());
        builder.Services.AddSingleton(workshop.GetRequiredService<AssistantDoor>());
        builder.Services.AddSingleton(workshop.GetRequiredService<AssistantHistory>());
        builder.Services.AddSingleton(workshop.GetRequiredService<MediaCatalog>());
        builder.Services.AddSingleton(workshop.GetRequiredService<MediaTransfers>());
        builder.Services.AddSingleton(workshop.GetRequiredService<MediaIntake>());
        builder.Services.AddSingleton(workshop.GetRequiredService<MediaDownloader>());
        builder.Services.AddSingleton(workshop.GetRequiredService<Thumbnails>());
        builder.Services.AddSingleton<UploadLinks>();
        builder.Services.AddScoped<AssistantWriter>();
        builder.Services.AddHttpContextAccessor();
        builder.Services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new() { Name = "viginti", Title = "Viginti", Version = "1" };
                options.ServerInstructions = Instructions.Text;
            })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<ReadingTools>()
            .WithTools<WritingTools>()
            .WithTools<MediaTools>()
            .WithTools<StagingTools>();

        _site = builder.Build();
        _site.UseRequestLocalization(Texts.Languages);
        _site.Use(CheckAsync);
        _site.MapOAuth();
        _site.MapUploads();
        _site.MapMcp(OAuthEndpoints.McpPath);
        await _site.StartAsync(cancellation);
    }

    public async Task StopAsync(CancellationToken cancellation)
    {
        if (_site is null)
            return;
        await _site.StopAsync(cancellation);
        await _site.DisposeAsync();
    }

    /// <summary>Everything takes a token, except what says otherwise.</summary>
    private static async Task CheckAsync(HttpContext http, RequestDelegate next)
    {
        AssistantDoor door = http.RequestServices.GetRequiredService<AssistantDoor>();
        AssistantSettings settings = await door.SettingsAsync(http.RequestAborted);
        if (settings.Address is null || http.GetEndpoint() is not { } endpoint)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        http.Features.Set(settings);
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
        {
            string header = http.Request.Headers.Authorization.ToString();
            const string Scheme = "Bearer ";
            AssistantAccess? access = header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
                ? await door.RecogniseAsync(header[Scheme.Length..].Trim(), http.RequestAborted)
                : null;
            if (access is null)
            {
                string error = header.Length > 0 ? "error=\"invalid_token\", " : "";
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                http.Response.Headers.WWWAuthenticate =
                    $"Bearer {error}resource_metadata=\"{OAuthEndpoints.MetadataAddress(settings.Address)}\"";
                return;
            }
            http.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, access.Name), new Claim(ClaimTypes.NameIdentifier, access.Id)], "Bearer"));
        }
        await next(http);
    }
}

public static class AssistantContext
{
    public static AssistantSettings Settings(this HttpContext http) => http.Features.Get<AssistantSettings>()!;

    public static string Address(this HttpContext http) => http.Settings().Address!;
}
