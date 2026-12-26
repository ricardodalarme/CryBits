using CryBits.Contracts.Common;
using CryBits.Content.Definitions;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>
/// A request to spend one unspent stat point on one primary attribute or one content-defined stat.
/// </summary>
/// <remarks>Whether the entity is a living player with a point to spend is decided by the leveling system.</remarks>
public readonly record struct AllocateStatCommand
{
    /// <summary>The longest stat key a request can name.</summary>
    public const int MaxStatKeyLength = 32;

    /// <summary>Creates a stat allocation request for a built-in attribute.</summary>
    /// <param name="actor">The entity that spends the point.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="attribute">The attribute that receives the point.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is <see cref="EntityHandle.None"/>, or
    /// <paramref name="attribute"/> is not a declared attribute.
    /// </exception>
    public AllocateStatCommand(EntityHandle actor, uint sequence, AttributeKind attribute)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        CommandGuard.Defined(attribute, nameof(attribute));

        Actor = actor;
        Sequence = sequence;
        Attribute = attribute;
        _statKey = default;
    }

    /// <summary>Creates a stat allocation request for a content-defined stat.</summary>
    /// <param name="actor">The entity that spends the point.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="statKey">The stable key of the content-defined stat, such as <c>luck</c>.</param>
    /// <exception cref="CommandValidationException">
    /// <paramref name="sequence"/> is zero, <paramref name="actor"/> is <see cref="EntityHandle.None"/>, or
    /// <paramref name="statKey"/> is empty or longer than <see cref="MaxStatKeyLength"/>.
    /// </exception>
    public AllocateStatCommand(EntityHandle actor, uint sequence, string statKey)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        if (string.IsNullOrWhiteSpace(statKey) || statKey.Length > MaxStatKeyLength)
        {
            throw new CommandValidationException(
                CommandRejectionReason.InvalidState,
                $"A content stat key must be 1 to {MaxStatKeyLength} characters long.");
        }

        Actor = actor;
        Sequence = sequence;
        Attribute = AttributeKind.Strength;
        _statKey = FixedString32.From(statKey);
    }

    /// <summary>Gets the entity that spends the point.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence of the request.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the attribute that receives the point when <see cref="StatKey"/> is absent.</summary>
    public AttributeKind Attribute { get; }

    /// <summary>Gets the content-defined stat key, or <see langword="null"/> for a built-in attribute.</summary>
    public string? StatKey => _statKey.IsEmpty ? null : _statKey.ToString();

    private readonly FixedString32 _statKey;
}
