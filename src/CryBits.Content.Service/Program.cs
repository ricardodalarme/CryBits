using CryBits.Content.Service.Content;
using CryBits.Content.Service.Grpc;
using CryBits.Content.Service.Hosting;
using CryBits.Content.Service.Persistence;
using CryBits.Content.Store;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration
    .GetSection(ContentServiceOptions.SectionName)
    .Get<ContentServiceOptions>() ?? new ContentServiceOptions();

var connectionString = builder.Configuration.GetConnectionString("ContentDatabase");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "The content database connection string 'ConnectionStrings:ContentDatabase' is required. " +
        "The content database is separate from the game database.");
}

builder.Services.AddContentService(connectionString, options);

// The checked-in appsettings.json supplies an h2c endpoint for local tooling. A deployment can
// override it with any Kestrel endpoint shape, including a TLS endpoint with a certificate.
if (!builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
{
    builder.WebHost.ConfigureKestrel(kestrel =>
        kestrel.ListenAnyIP(5180, listen => listen.Protocols = HttpProtocols.Http2));
}

var app = builder.Build();

await app.Services.EnsureContentSchemaAsync().ConfigureAwait(false);

app.MapGrpcService<WorkspacesGrpcService>();
app.MapGrpcService<AssetsGrpcService>();
app.MapGrpcService<RevisionsGrpcService>();
app.MapGrpcService<ValidationGrpcService>();
app.MapHealthChecks("/healthz");
app.MapGet(
    "/metrics",
    (ContentMetrics metrics) => Results.Text(metrics.ToPrometheusText(), "text/plain; version=0.0.4"));
app.MapGet("/", () => Results.Text("CryBits content service. Use the content.v1 gRPC protocol."));

app.Run();

/// <summary>The content service host, exposed for integration tests.</summary>
public partial class Program;
