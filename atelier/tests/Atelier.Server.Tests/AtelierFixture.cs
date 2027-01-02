using System.Collections.Concurrent;
using System.Net;
using Atelier.Server.Assistant;
using Atelier.Server.Library;
using Atelier.Server.Tests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Testcontainers.MongoDb;

[assembly: AssemblyFixture(typeof(AtelierFixture))]

namespace Atelier.Server.Tests;

/// <summary>The real application on a real MongoDB, started once for all the tests.</summary>
public sealed class AtelierFixture : IAsyncLifetime
{
    private readonly MongoDbContainer _mongo = new MongoDbBuilder("mongo:4.4").Build();
    private WebApplicationFactory<Program>? _application;

    private readonly DirectoryInfo _data = Directory.CreateTempSubdirectory("atelier-");

    public string LibraryRoot => Path.Combine(_data.FullName, "bibliotheque");

    /// <summary>The port of the assistants, a real one.</summary>
    public string AssistantUrl { get; private set; } = null!;

    /// <summary>To put back what older versions wrote.</summary>
    public IMongoCollection<BsonDocument> Medias => new MongoClient(_mongo.GetConnectionString())
        .GetDatabase(_application!.Services.GetRequiredService<IConfiguration>()["Mongo:Database"]).GetCollection<BsonDocument>("medias");

    public FakeInternet Internet { get; } = new();

    public HttpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(LibraryRoot);
        await _mongo.StartAsync();
        _application = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseSetting("Mongo:Connection", _mongo.GetConnectionString())
                .UseSetting("Library:Directory", LibraryRoot)
                .UseSetting("Library:Thumbnails", Path.Combine(_data.FullName, "vignettes"))
                .UseSetting("Assistant:Urls", "http://127.0.0.1:0")
                .ConfigureTestServices(services => services.AddSingleton<HttpMessageHandler>(Internet)));
        Client = _application.CreateClient();
        AssistantUrl = _application.Services.GetRequiredService<AssistantSite>().Urls.Single();
    }

    public async ValueTask DisposeAsync()
    {
        if (_application is not null)
            await _application.DisposeAsync();
        await _mongo.DisposeAsync();
        _data.Delete(recursive: true);
    }
}

/// <summary>Serves some files under made-up names. Any other address goes through the real checks.</summary>
public sealed class FakeInternet() : DelegatingHandler(MediaDownloader.PublicOnly())
{
    public ConcurrentDictionary<string, byte[]> Files { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
        request.RequestUri!.Host != "files.example.org" ? base.SendAsync(request, cancellation)
        : Task.FromResult(Files.TryGetValue(request.RequestUri.AbsolutePath, out byte[]? file)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
}
