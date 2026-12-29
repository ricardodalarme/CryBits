using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Statuses;

/// <summary>Remove a beneficial status.</summary>
/// <param name="Status">The status.</param>
[Command("rpg.cancel_status")]
public readonly partial record struct CancelStatus(ContentId<StatusDefinition> Status) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.NonEmpty(Status, nameof(Status));
    }
}
