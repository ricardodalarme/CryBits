using CryBits.Client.Composition;
using CryBits.Client.Composition.Content;
using CryBits.Client.Host;
using CryBits.Net.Abstractions;
using CryBits.Net.Loopback;
using CryBits.Offline.Host;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);

string database = ResolveDatabase(builder.Configuration, args);
var loopback = new TransportAddress("127.0.0.1", 0);
var network = new LoopbackNetwork(LoopbackNetworkOptions.Default);

ApplyDefaults(builder.Configuration, database);

_ = builder.Configuration.ValidateClientOptions();

builder.Services.AddSingleton(network);
builder.Services.AddCryBitsServer(builder.Configuration);

// The embedded server binds no socket: the loopback listener is an in-memory transport adapter with the
// production accept loop, framing, and session manager on top.
builder.Services.RemoveAll<IServerTransportFactory>();
builder.Services.AddSingleton<IServerTransportFactory>(
    _ => new LoopbackServerTransportFactory(network, loopback));

builder.Services.AddSingleton<OfflineZoneLayout>();
builder.Services.RemoveAll<IServerZoneLayout>();
builder.Services.AddSingleton<IServerZoneLayout>(provider => provider.GetRequiredService<OfflineZoneLayout>());

builder.Services.AddCryBitsClient(builder.Configuration);
builder.Services.AddCryBitsOfflineTransport(network, loopback);

builder.Services.AddHostedService<LoopbackPumpService>();
builder.Services.AddSingleton<OfflineBootstrapService>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<OfflineBootstrapService>());
builder.Services.AddCryBitsClientHost();

builder.AddClientLogging();

using IHost host = builder.Build();

ServerOptions serverOptions = host.Services.GetRequiredService<IOptions<ServerOptions>>().Value;
await PersistenceBootstrapper.ApplyMigrationsAsync(serverOptions);

await host.RunAsync();

static string ResolveDatabase(IConfiguration configuration, string[] args)
{
    var configured = configuration[$"{ServerOptions.SectionName}:ConnectionString"];
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return configured;
    }

    for (var index = 0; index < args.Length; index++)
    {
        if (args[index] == "--database" && index + 1 < args.Length)
        {
            return "Data Source=" + Path.GetFullPath(args[index + 1]);
        }
    }

    return "Data Source=" + Path.GetFullPath("offline.db");
}

static void ApplyDefaults(IConfigurationManager configuration, string database)
{
    string section = ClientCompositionOptions.SectionName;

    var defaults = new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        [$"{ServerOptions.SectionName}:ConnectionString"] = database,
        [$"{ServerOptions.SectionName}:Persistence:Provider"] = "Sqlite",
        [$"{ServerOptions.SectionName}:ContentServiceEndpoint"] = "",
        [$"{ServerOptions.SectionName}:Network:ListenPort"] = "0",
        [$"{ServerOptions.SectionName}:TickRate"] = "30",
        [$"{ServerOptions.SectionName}:SnapshotRate"] = "30",
        [$"{section}:Offline"] = "true",
        [$"{section}:Connection:Host"] = "127.0.0.1",
        [$"{section}:Connection:Port"] = "1",
        [$"{section}:Connection:ZoneId"] = OfflineDefaults.Zone.Value.ToString("D"),
        [$"{section}:Content:CacheDirectory"] = Path.GetFullPath("offline-content"),
        [$"{section}:Content:Revision"] = OfflineDefaults.ContentRevision.Value.ToString("D"),
        [$"{section}:Shell:ApplicationName"] = "CryBits Offline",
        [$"{section}:Host:Headless"] = "true",
        [$"{section}:Shell:ShowWindow"] = "false",
    };

    configuration.AddInMemoryCollection(defaults);
}
