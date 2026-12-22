using CryBits.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);

// Standard output carries the protocol, so every log line goes to standard error.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton(new Repository(Repository.Find()));
builder.Services.AddSingleton<PlaySession>();
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<PlayTools>();

// The container disposes the session when the client closes the pipe, which stops everything it started.
await builder.Build().RunAsync();
