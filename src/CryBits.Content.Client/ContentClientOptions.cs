namespace CryBits.Content.Client;

/// <summary>Configuration of the content tooling client.</summary>
/// <remarks>
/// The token is supplied by the caller and is never logged. Retry applies only to transient
/// unavailability and deadline expiry; a failed validation or a conflict is returned immediately.
/// </remarks>
public sealed class ContentClientOptions
{
    /// <summary>The gRPC endpoint, such as <c>http://localhost:5180</c>.</summary>
    public required string Address { get; init; }

    /// <summary>The bearer token, or <see langword="null"/> when the endpoint is anonymous.</summary>
    public string? Token { get; init; }

    /// <summary>The number of retries after the first attempt.</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>The first retry delay.</summary>
    public TimeSpan InitialBackoff { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>The maximum retry delay.</summary>
    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The per-call deadline, or <see langword="null"/> for no deadline.</summary>
    public TimeSpan? Deadline { get; init; } = TimeSpan.FromSeconds(30);
}
