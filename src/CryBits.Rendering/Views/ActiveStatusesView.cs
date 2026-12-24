using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Rendering.Views;

/// <summary>One active status effect entry replicated to clients for HUD, target, and party display.</summary>
/// <param name="StatusId">The status definition identity.</param>
/// <param name="Caster">The entity that applied the status, or <see cref="EntityKey.Empty"/>.</param>
/// <param name="ExpiresAtTick">The simulation tick when the status expires, or 0 for permanent.</param>
/// <param name="ShieldRemaining">Remaining absorptive shield HP.</param>
/// <param name="Stacks">Stack count (1..99).</param>
public readonly record struct ActiveStatusView(
    ContentId<StatusDefinition> StatusId,
    EntityKey Caster,
    long ExpiresAtTick,
    int ShieldRemaining,
    byte Stacks);

/// <summary>The presentation view of all active status effects on an entity.</summary>
public sealed class ActiveStatusesView : IEquatable<ActiveStatusesView>
{
    /// <summary>Creates a view from active status entries.</summary>
    public ActiveStatusesView(ImmutableArray<ActiveStatusView> entries)
    {
        Entries = entries.IsDefault ? ImmutableArray<ActiveStatusView>.Empty : entries;
    }

    /// <summary>The empty status set.</summary>
    public static ActiveStatusesView Empty { get; } = new(ImmutableArray<ActiveStatusView>.Empty);

    /// <summary>The active status entries in slot order.</summary>
    public ImmutableArray<ActiveStatusView> Entries { get; }

    /// <summary>Whether no statuses are active.</summary>
    public bool IsEmpty => Entries.IsEmpty;

    /// <inheritdoc />
    public bool Equals(ActiveStatusesView? other) =>
        other is not null && Entries.AsSpan().SequenceEqual(other.Entries.AsSpan());

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ActiveStatusesView other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        for (var i = 0; i < Entries.Length; i++)
        {
            hash.Add(Entries[i]);
        }

        return hash.ToHashCode();
    }
}
