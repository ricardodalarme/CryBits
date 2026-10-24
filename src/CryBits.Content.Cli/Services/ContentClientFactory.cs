using CryBits.Content.Client;

namespace CryBits.Content.Cli.Services;

/// <summary>Creates a configured content client.</summary>
/// <remarks>
/// The endpoint and token come from command options first and environment variables second. Neither is
/// written to output or logs.
/// </remarks>
public interface IContentClientFactory
{
    /// <summary>Creates a client.</summary>
    /// <param name="server">The endpoint option, or <see langword="null"/>.</param>
    /// <param name="token">The token option, or <see langword="null"/>.</param>
    /// <returns>A disposable client.</returns>
    ContentServiceClient Create(string? server, string? token);
}

/// <inheritdoc />
public sealed class ContentClientFactory : IContentClientFactory
{
    /// <summary>The environment variable that supplies the default endpoint.</summary>
    public const string ServerVariable = "CRYBITS_CONTENT_SERVER";

    /// <summary>The environment variable that supplies the default token.</summary>
    public const string TokenVariable = "CRYBITS_CONTENT_TOKEN";

    /// <summary>The default local endpoint.</summary>
    public const string DefaultServer = "http://localhost:5180";

    /// <inheritdoc />
    public ContentServiceClient Create(string? server, string? token)
    {
        var address = string.IsNullOrWhiteSpace(server)
            ? Environment.GetEnvironmentVariable(ServerVariable) ?? DefaultServer
            : server;
        var credential = string.IsNullOrWhiteSpace(token)
            ? Environment.GetEnvironmentVariable(TokenVariable)
            : token;

        return new ContentServiceClient(
            new ContentClientOptions
            {
                Address = address,
                Token = credential,
            });
    }
}
