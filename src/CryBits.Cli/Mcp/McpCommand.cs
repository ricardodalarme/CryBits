using CryBits.Cli.Mcp.Content;
using CryBits.Cli.Mcp.Editor;
using CryBits.Cli.Mcp.Play;
using CryBits.Cli.Mcp.Replay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Spectre.Console.Cli;

namespace CryBits.Cli.Mcp;

/// <summary><c>crybits mcp</c>: serves the make, edit and play tools to an AI agent over standard input and output.</summary>
public sealed class McpCommand : AsyncCommand
{
    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        var builder = Host.CreateApplicationBuilder();

        // Standard output carries the protocol, so every log line goes to standard error.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.AddSingleton(new Repository(Repository.Find()));
        builder.Services.AddSingleton<PlaySession>();
        builder.Services.AddSingleton<ContentSession>();
        builder.Services.AddSingleton<EditorSessionRegistry>();
        builder.Services.AddSingleton<EditorTools>();
        builder
            .Services.AddMcpServer()
            .WithStdioServerTransport()
            .WithTools<PlayTools>()
            .WithTools<WindowTools>()
            .WithTools<RecordingTools>()
            .WithTools<ContentTools>()
            .WithTools<EditorTools>()
            .WithRequestFilters(static filters => filters.AddCallToolFilter(ToolErrors.Explain));

        // The container disposes the session when the client closes the pipe, which stops everything it started.
        using var host = builder.Build();
        var editors = host.Services.GetRequiredService<EditorSessionRegistry>();
        try
        {
            await host.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Closing the MCP pipe must also close every headless editor process it started.
            await editors.DisposeAsync().ConfigureAwait(false);
        }

        return 0;
    }
}
