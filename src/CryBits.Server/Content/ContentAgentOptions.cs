using CryBits.Content.Catalogs;

namespace CryBits.Server.Content;

/// <summary>
/// Configuration of the live content agent.
/// </summary>
/// <remarks>
/// <para>
/// The endpoint and the bearer token are deployment values supplied by configuration or the
/// environment; they are never compiled in. The token is never logged, echoed in a failure, or exposed
/// through health.
/// </para>
/// <para>
/// The values are plain properties so configuration binding can populate them; the agent validates them
/// once at startup.
/// </para>
/// </remarks>
public sealed class ContentAgentOptions
{
    /// <summary>The configuration section the host binds by default.</summary>
    public const string SectionName = "Content";

    /// <summary>
    /// The content service gRPC endpoint. Empty means the agent has no endpoint; the composition root
    /// falls back to <c>Server:ContentServiceEndpoint</c> before the agent sees it.
    /// </summary>
    public string Endpoint { get; set; } = "";

    /// <summary>The bearer token used for content-service calls. Never logged.</summary>
    public string Token { get; set; } = "";

    /// <summary>The content schema version this server supports.</summary>
    public ContentSchemaVersion SchemaVersion { get; set; } = ContentSchemaVersion.Current;

    /// <summary>How often the agent re-reads the live revision when no watch event arrives, in milliseconds.</summary>
    public int PollIntervalMilliseconds { get; set; } = 5000;

    /// <summary>The first retry delay after a failed activation, in milliseconds.</summary>
    public int InitialBackoffMilliseconds { get; set; } = 250;

    /// <summary>The maximum retry delay after repeated failed activations, in milliseconds.</summary>
    public int MaxBackoffMilliseconds { get; set; } = 30_000;

    /// <summary>How long to wait before re-opening a revision watch stream that ended, in milliseconds.</summary>
    public int WatchRetryMilliseconds { get; set; } = 5000;

    /// <summary>
    /// How long startup may wait for the first activation attempt, in milliseconds.
    /// </summary>
    /// <remarks>
    /// An unreachable content service must not hold the listener bind for the client deadline or fail
    /// host startup. When the budget expires the host starts with content not-ready and the agent keeps
    /// polling in the background.
    /// </remarks>
    public int StartupBudgetMilliseconds { get; set; } = 5000;

    /// <summary>The poll interval as a duration.</summary>
    public TimeSpan PollInterval => TimeSpan.FromMilliseconds(PollIntervalMilliseconds);

    /// <summary>The first retry delay as a duration.</summary>
    public TimeSpan InitialBackoff => TimeSpan.FromMilliseconds(InitialBackoffMilliseconds);

    /// <summary>The maximum retry delay as a duration.</summary>
    public TimeSpan MaxBackoff => TimeSpan.FromMilliseconds(MaxBackoffMilliseconds);

    /// <summary>The watch re-open delay as a duration.</summary>
    public TimeSpan WatchRetry => TimeSpan.FromMilliseconds(WatchRetryMilliseconds);

    /// <summary>The startup budget as a duration.</summary>
    public TimeSpan StartupBudget => TimeSpan.FromMilliseconds(StartupBudgetMilliseconds);
}
