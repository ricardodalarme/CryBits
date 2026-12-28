using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CryBits.Cli.Mcp;

/// <summary>Tells an agent what was wrong with a call, such as a missing or wrongly shaped argument.</summary>
internal static class ToolErrors
{
    /// <summary>
    /// A call filter. The SDK only repeats the message of an <see cref="McpException"/> and answers anything
    /// else with "An error occurred", which leaves the agent guessing. The server runs on the maker's own
    /// machine, so nothing is hidden from them.
    /// </summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Explain(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next
    ) =>
        async (context, cancellationToken) =>
        {
            try
            {
                return await next(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not (McpException or OperationCanceledException))
            {
                var expected =
                    context.MatchedPrimitive is McpServerTool tool
                    && tool.ProtocolTool.InputSchema.TryGetProperty("properties", out var properties)
                        ? string.Join(
                            ", ",
                            properties
                                .EnumerateObject()
                                .Select(static property =>
                                    property.Value.TryGetProperty("type", out var type)
                                        ? $"{property.Name} ({type})"
                                        : property.Name
                                )
                        )
                        : string.Empty;
                var message = $"{context.Params?.Name}: {exception.Message}";
                return new CallToolResult
                {
                    IsError = true,
                    Content =
                    [
                        new TextContentBlock
                        {
                            Text = expected.Length == 0 ? message : $"{message} Its arguments are: {expected}.",
                        },
                    ],
                };
            }
        };
}
