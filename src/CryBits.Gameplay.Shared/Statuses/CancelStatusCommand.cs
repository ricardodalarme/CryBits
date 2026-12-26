using CryBits.Contracts.Common;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Statuses;

/// <summary>
/// A player request to cancel (right-click remove) one of their own beneficial active statuses.
/// </summary>
public readonly record struct CancelStatusCommand
{
    /// <summary>Creates a cancel-status request.</summary>
    /// <param name="actor">The entity cancelling one of its own positive statuses.</param>
    /// <param name="sequence">The monotonic client sequence; must be non-zero.</param>
    /// <param name="statusId">The status definition identity to cancel.</param>
    public CancelStatusCommand(EntityHandle actor, uint sequence, ContentId<StatusDefinition> statusId)
    {
        CommandGuard.Sequence(sequence);
        CommandGuard.Required(actor, nameof(actor));
        if (statusId.IsEmpty)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                "A status identity is required to cancel a status.");
        }

        Actor = actor;
        Sequence = sequence;
        StatusId = statusId;
    }

    /// <summary>Gets the entity cancelling the status.</summary>
    public EntityHandle Actor { get; }

    /// <summary>Gets the monotonic client sequence.</summary>
    public uint Sequence { get; }

    /// <summary>Gets the status definition identity to cancel.</summary>
    public ContentId<StatusDefinition> StatusId { get; }
}
