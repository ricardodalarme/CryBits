namespace CryBits.Persistence.Records;

/// <summary>
/// A durable snapshot of world-scope variables persisted across server restarts.
/// </summary>
/// <param name="ScopeKey">Stable scope identifier (such as <c>"world"</c>).</param>
/// <param name="StateJson">Canonical JSON serialized by <c>VariableStore.ExportWorldJson</c>.</param>
/// <param name="Version">Monotonically increasing persistence version.</param>
/// <param name="UpdatedAt">UTC timestamp of the last durable write.</param>
public sealed record WorldVariableStateRecord(
    string ScopeKey,
    string StateJson,
    long Version,
    DateTimeOffset UpdatedAt
);
