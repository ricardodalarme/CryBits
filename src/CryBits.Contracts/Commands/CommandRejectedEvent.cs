using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Contracts.Commands;

/// <summary>
/// A fact: a command was rejected and nothing changed.
/// </summary>
/// <remarks>
/// The event echoes the client sequence so the client can retire the pending command and reconcile.
/// Rejections never abort a tick and never throw; the reason carries the structured cause.
/// </remarks>
/// <param name="Actor">The zone-local handle of the entity that issued the command.</param>
/// <param name="Sequence">The client sequence of the rejected command.</param>
/// <param name="Reason">The structured reason for the rejection.</param>
/// <param name="Tick">The tick at which the command was rejected.</param>
/// <param name="Text">For <see cref="CommandRejectionReason.Custom"/>, the localization key of the words to show.</param>
[Event("rpg.command_rejected")]
public readonly partial record struct CommandRejectedEvent(
    EntityHandle Actor,
    uint Sequence,
    CommandRejectionReason Reason,
    Tick Tick,
    RefusalText Text = default
);
