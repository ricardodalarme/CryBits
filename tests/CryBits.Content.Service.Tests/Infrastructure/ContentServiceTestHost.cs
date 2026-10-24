using System.Net;
using CryBits.Content.Client;
using CryBits.Content.Service.Content;
using CryBits.Content.Service.Contracts;
using CryBits.Content.Service.Grpc;
using CryBits.Content.Service.Hosting;
using CryBits.Content.Service.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Content.Service.Tests.Infrastructure;

/// <summary>A real content-service host with an isolated database and store.</summary>
internal sealed class ContentServiceTestHost : IAsyncDisposable
{
    public const string EditorToken = "editor-token";
    public const string PublisherToken = "publisher-token";
    public const string AdminToken = "admin-token";

    private readonly WebApplication _app;

    private ContentServiceTestHost(WebApplication app, string address, string storeRoot, string? databasePath = null)
    {
        _app = app;
        Address = address;
        StoreRoot = storeRoot;
        DatabasePath = databasePath;
    }

    public string Address { get; }

    public string StoreRoot { get; }

    public string? DatabasePath { get; }

    public IServiceProvider Services => _app.Services;

    public static async Task<ContentServiceTestHost> CreateAsync()
    {
        var connectionString = await ContentTestDatabase.CreateAsync().ConfigureAwait(false);
        var storeRoot = Path.Combine(Path.GetTempPath(), "crybits-content-test-" + Path.GetRandomFileName());

        var options = new ContentServiceOptions
        {
            StoreRoot = storeRoot,
            MaxAssetBytes = 8 * 1024 * 1024,
            Tokens = new Dictionary<string, ContentTokenOptions>(StringComparer.Ordinal)
            {
                [EditorToken] = new() { Actor = "editor", Roles = [ContentRoles.Editor] },
                [PublisherToken] = new() { Actor = "publisher", Roles = [ContentRoles.Editor, ContentRoles.Publisher] },
                [AdminToken] = new() { Actor = "admin", Roles = [ContentRoles.Admin] },
            },
        };

        var builder = WebApplication.CreateBuilder();
        // The service appsettings declares the production endpoint; a test host owns its port.
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));
        builder.Services.AddContentService(connectionString, options);

        var app = builder.Build();
        await app.Services.EnsureContentSchemaAsync().ConfigureAwait(false);

        app.MapGrpcService<WorkspacesGrpcService>();
        app.MapGrpcService<AssetsGrpcService>();
        app.MapGrpcService<RevisionsGrpcService>();
        app.MapGrpcService<ValidationGrpcService>();
        await app.StartAsync().ConfigureAwait(false);

        var addresses = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses;
        var address = addresses.First();
        return new ContentServiceTestHost(app, address, storeRoot);
    }

    /// <summary>Creates a gRPC host over SQLite for transport coverage without Docker.</summary>
    public static async Task<ContentServiceTestHost> CreateSqliteAsync(int maxAssetBytes = 8 * 1024 * 1024)
    {
        var databasePath = Path.Combine(Path.GetTempPath(), "crybits-content-grpc-" + Path.GetRandomFileName() + ".db");
        var storeRoot = Path.Combine(Path.GetTempPath(), "crybits-content-grpc-store-" + Path.GetRandomFileName());

        var options = new ContentServiceOptions
        {
            StoreRoot = storeRoot,
            MaxAssetBytes = maxAssetBytes,
            Tokens = new Dictionary<string, ContentTokenOptions>(StringComparer.Ordinal)
            {
                [EditorToken] = new() { Actor = "editor", Roles = [ContentRoles.Editor] },
                [PublisherToken] = new() { Actor = "publisher", Roles = [ContentRoles.Editor, ContentRoles.Publisher] },
                [AdminToken] = new() { Actor = "admin", Roles = [ContentRoles.Admin] },
            },
        };

        var builder = WebApplication.CreateBuilder();
        // The service appsettings declares the production endpoint; a test host owns its port.
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = HttpProtocols.Http2));

        builder.Services.AddLogging();
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IContentTokenDirectory>(new ConfiguredContentTokenDirectory(options));
        builder.Services.AddSingleton(sp => new ContentAuthInterceptor(
            sp.GetRequiredService<IContentTokenDirectory>()));
        builder.Services.AddDbContextFactory<ContentServiceDbContext>(
            database => database.UseSqlite($"Data Source={databasePath}"));
        var store = new CryBits.Content.Store.FileSystemContentStore(
            new CryBits.Content.Store.FileSystemContentStoreOptions { RootPath = storeRoot });
        builder.Services.AddSingleton<CryBits.Content.Store.IContentBundleStore>(store);
        builder.Services.AddSingleton<CryBits.Content.Store.IContentAssetStore>(store);
        builder.Services.AddSingleton<CryBits.Content.Store.IContentStoreMaintenance>(store);
        builder.Services.AddSingleton<ContentMetrics>();
        builder.Services.AddSingleton<RevisionWatchHub>();
        builder.Services.AddSingleton<ContentWorkspaceService>();
        builder.Services.AddSingleton<ContentPublishService>();
        builder.Services.AddGrpc(grpc =>
        {
            ContentGrpcLimits.Apply(grpc);
            grpc.Interceptors.Add<ContentAuthInterceptor>();
        });
        builder.Services.AddHealthChecks();

        var app = builder.Build();
        await using (var context = await app.Services
            .GetRequiredService<IDbContextFactory<ContentServiceDbContext>>()
            .CreateDbContextAsync()
            .ConfigureAwait(false))
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }

        app.MapGrpcService<WorkspacesGrpcService>();
        app.MapGrpcService<AssetsGrpcService>();
        app.MapGrpcService<RevisionsGrpcService>();
        app.MapGrpcService<ValidationGrpcService>();
        await app.StartAsync().ConfigureAwait(false);

        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.First();
        return new ContentServiceTestHost(app, address, storeRoot, databasePath);
    }

    public ContentServiceClient CreateClient(string? token = EditorToken) =>
        new(
            new ContentClientOptions
            {
                Address = Address,
                Token = token,
                MaxRetries = 1,
                InitialBackoff = TimeSpan.FromMilliseconds(10),
                MaxBackoff = TimeSpan.FromMilliseconds(50),
                Deadline = TimeSpan.FromSeconds(10),
            });

    public T GetRequiredService<T>()
        where T : notnull => Services.GetRequiredService<T>();

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
        try
        {
            if (Directory.Exists(StoreRoot))
            {
                Directory.Delete(StoreRoot, recursive: true);
            }

            if (DatabasePath is not null && File.Exists(DatabasePath))
            {
                File.Delete(DatabasePath);
            }
        }
        catch (IOException)
        {
            // A leftover temp directory is not a test failure.
        }
    }
}
