using Microsoft.Extensions.Options;

namespace CryBits.Client.Composition;

/// <summary>
/// Validates <see cref="ClientCompositionOptions"/> before any socket, file, or device is touched.
/// </summary>
/// <remarks>
/// The validator is the fail-fast contract: an online client without a content service, a server endpoint,
/// or a certificate trust decision is refused at startup with a message that names the missing section but
/// never includes a token or a certificate password. An offline client validates only the local paths.
/// </remarks>
public sealed class ClientCompositionOptionsValidator : IValidateOptions<ClientCompositionOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, ClientCompositionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        ValidateHost(options, failures);
        ValidateShell(options.Shell, failures);
        ValidateAudio(options.Audio, failures);
        ValidateContent(options, failures);
        ValidateConnection(options, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateHost(ClientCompositionOptions options, List<string> failures)
    {
        if (options.Host.ShutdownTimeoutSeconds <= 0)
        {
            failures.Add("Client:Host:ShutdownTimeoutSeconds must be positive.");
        }

        if (options.Host.FrameIntervalMilliseconds <= 0)
        {
            failures.Add("Client:Host:FrameIntervalMilliseconds must be positive.");
        }

        if (options.Host.ShutdownDrainFrames < 0)
        {
            failures.Add("Client:Host:ShutdownDrainFrames must not be negative.");
        }
    }

    private static void ValidateShell(ClientShellOptions shell, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(shell.ApplicationName))
        {
            failures.Add("Client:Shell:ApplicationName must not be empty.");
        }

        if (shell.ChatHistoryLimit <= 0)
        {
            failures.Add("Client:Shell:ChatHistoryLimit must be positive.");
        }

        if (shell.ToastLifetimeFrames <= 0)
        {
            failures.Add("Client:Shell:ToastLifetimeFrames must be positive.");
        }
    }

    private static void ValidateAudio(ClientAudioOptions audio, List<string> failures)
    {
        if (audio.MasterVolume is < 0f or > 1f)
        {
            failures.Add("Client:Audio:MasterVolume must be between 0 and 1.");
        }

        if (audio.ChannelCapacity <= 0)
        {
            failures.Add("Client:Audio:ChannelCapacity must be positive.");
        }
    }

    private static void ValidateContent(ClientCompositionOptions options, List<string> failures)
    {
        ClientContentOptions content = options.Content;

        if (content.ByteBudget <= 0)
        {
            failures.Add("Client:Content:ByteBudget must be positive.");
        }

        if (string.IsNullOrWhiteSpace(content.CacheDirectory))
        {
            failures.Add("Client:Content:CacheDirectory must not be empty.");
        }

        if (!string.IsNullOrWhiteSpace(content.Revision)
            && !Guid.TryParse(content.Revision, out _))
        {
            failures.Add("Client:Content:Revision must be a GUID when set.");
        }

        if (options.Offline)
        {
            return;
        }

        if (!content.HasService)
        {
            failures.Add(
                "Client:Content:Address is required for an online client. Configure the content service or start the offline host.");
        }

        if (string.IsNullOrWhiteSpace(content.Token) && string.IsNullOrWhiteSpace(content.TokenFile))
        {
            failures.Add("Client:Content:Token or Client:Content:TokenFile is required for an online client.");
        }
    }

    private static void ValidateConnection(ClientCompositionOptions options, List<string> failures)
    {
        if (options.Offline)
        {
            return;
        }

        ClientConnectionOptions connection = options.Connection;

        if (string.IsNullOrWhiteSpace(connection.Host))
        {
            failures.Add("Client:Connection:Host is required for an online client.");
        }

        if (connection.Port is <= 0 or > 65_535)
        {
            failures.Add("Client:Connection:Port must be between 1 and 65535.");
        }

        if (connection.ZoneId == Guid.Empty)
        {
            failures.Add(
                "Client:Connection:ZoneId is required until protocol v1 announces the zone before ZoneReady.");
        }

        if (!connection.HasTrustDecision)
        {
            failures.Add(
                "Client:Connection requires a server certificate pin or a certificate path; an untrusted server is never accepted.");
        }

        if (!string.IsNullOrWhiteSpace(connection.ServerCertificateFingerprint)
            && !string.IsNullOrWhiteSpace(connection.ServerCertificatePath))
        {
            failures.Add(
                "Client:Connection must configure exactly one of ServerCertificateFingerprint and ServerCertificatePath.");
        }

        if (connection.ProtocolHandshakeTimeoutMilliseconds <= 0)
        {
            failures.Add("Client:Connection:ProtocolHandshakeTimeoutMilliseconds must be positive.");
        }

        if (connection.HandshakeTimeoutSeconds <= 0)
        {
            failures.Add("Client:Connection:HandshakeTimeoutSeconds must be positive.");
        }
    }
}
