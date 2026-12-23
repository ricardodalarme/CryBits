namespace CryBits.Persistence.EntityFrameworkCore.Entities;

/// <summary>
/// Durable row holding serialized world-scope variable state.
/// </summary>
public sealed class WorldVariableStateEntity
{
    /// <summary>Stable scope key (primary key), e.g. <c>"world"</c>.</summary>
    public string ScopeKey { get; set; } = string.Empty;

    /// <summary>Canonical JSON payload of world-scope variables.</summary>
    public string StateJson { get; set; } = "{}";

    /// <summary>Monotonically increasing persistence version.</summary>
    public long Version { get; set; }

    /// <summary>UTC timestamp of the last durable save.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
