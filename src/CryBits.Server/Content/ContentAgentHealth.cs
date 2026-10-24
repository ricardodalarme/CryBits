using CryBits.Core.Ids;

namespace CryBits.Server.Content;

/// <summary>
/// Why the content agent could not keep the live revision current.
/// </summary>
/// <remarks>
/// The values are reported through health and metrics and must never be renumbered. New values are
/// appended.
/// </remarks>
public enum ContentAgentFailureCode
{
    /// <summary>No failure is recorded.</summary>
    None = 0,

    /// <summary>The content service could not be read or the bundle could not be downloaded.</summary>
    SourceUnavailable = 1,

    /// <summary>The downloaded bytes do not hash to the bundle identity the service recorded.</summary>
    HashMismatch = 2,

    /// <summary>The bundle could not be decoded into a snapshot.</summary>
    DecodeFailed = 3,

    /// <summary>The decoded snapshot failed content validation.</summary>
    ValidationFailed = 4,

    /// <summary>An unexpected local failure occurred while activating.</summary>
    Unexpected = 5,

    /// <summary>The decoded snapshot was compiled against a different content schema than this server supports.</summary>
    SchemaMismatch = 6,
}

/// <summary>
/// The last failure the content agent recorded.
/// </summary>
/// <param name="Code">The stable failure code.</param>
/// <param name="Detail">A bounded description that never contains a token, peer address, or bundle bytes.</param>
public readonly record struct ContentAgentFailure(ContentAgentFailureCode Code, string Detail);

/// <summary>
/// A point-in-time view of the content agent.
/// </summary>
/// <param name="LiveRevision">The revision currently published, or <see cref="ContentRevision.Empty"/>.</param>
/// <param name="IsReady">Whether a validated snapshot is published and playable.</param>
/// <param name="IsDegraded">Whether the last activation attempt failed while the previous revision stays live.</param>
/// <param name="ActivationCount">The number of revisions activated since startup.</param>
/// <param name="FailureCount">The number of failed activation attempts since startup.</param>
/// <param name="LastFailure">The most recent failure, or <see langword="null"/> after a success.</param>
/// <remarks>
/// Health is a snapshot value: the agent replaces it atomically, so a reader never observes a partially
/// updated revision and failure state together.
/// </remarks>
public sealed record ContentAgentHealth(
    ContentRevision LiveRevision,
    bool IsReady,
    bool IsDegraded,
    long ActivationCount,
    long FailureCount,
    ContentAgentFailure? LastFailure)
{
    /// <summary>The health of an agent that has not activated anything yet.</summary>
    public static ContentAgentHealth NotReady { get; } = new(
        ContentRevision.Empty,
        false,
        false,
        0,
        0,
        null);
}

/// <summary>
/// Exposes content-agent health to the server runtime without widening <see cref="IContentAgent"/>.
/// </summary>
/// <remarks>
/// The runtime reads health through this interface when its agent implements it, so alternate agent
/// implementations stay source-compatible.
/// </remarks>
public interface IContentAgentHealth
{
    /// <summary>The current health snapshot.</summary>
    ContentAgentHealth Health { get; }
}
