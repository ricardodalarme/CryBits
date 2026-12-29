using CryBits.Content.Definitions.Stats;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Progression;

/// <summary>Spend a stat point; an empty stat key names the attribute.</summary>
/// <param name="Attribute">The attribute.</param>
/// <param name="Stat">The stat.</param>
[Command("rpg.allocate_stat")]
public readonly partial record struct AllocateStat(AttributeKind Attribute, string Stat) : ICheckedCommand
{
    /// <summary>The longest stat key a request can name.</summary>
    public const int MaxStatKeyLength = 32;

    /// <inheritdoc />
    public void Check()
    {
        if (string.IsNullOrEmpty(Stat))
        {
            CommandGuard.Defined(Attribute, nameof(Attribute));
        }
        else if (string.IsNullOrWhiteSpace(Stat) || Stat.Length > MaxStatKeyLength)
        {
            throw new CommandValidationException(
                CommandRejectionReason.InvalidState,
                $"A content stat key must be 1 to {MaxStatKeyLength} characters long."
            );
        }
    }
}
