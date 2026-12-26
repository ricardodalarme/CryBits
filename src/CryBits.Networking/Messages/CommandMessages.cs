using CryBits.Contracts.Movement;
using CryBits.Contracts.Modules;

namespace CryBits.Networking.Messages;

/// <summary>One tick of movement input. Heading 0 stands.</summary>
[Message("rpg.move")]
public readonly partial record struct Move(uint Actor, uint Sequence, byte Heading, MovementMode Mode);
