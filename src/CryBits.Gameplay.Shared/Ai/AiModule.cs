using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;

namespace CryBits.Gameplay.Shared.Ai;

/// <summary>The shared part of NPCs and AI: NPC state, paths, aggro and mind.</summary>
public sealed class AiModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<NpcState>().AddComponent<PathFollow>().AddComponent<Aggro>().AddComponent<NpcMind>();
        game.AddEntityKind<NpcState>(EntityKind.Npc, typeof(Position), typeof(MovementState));
    }
}
