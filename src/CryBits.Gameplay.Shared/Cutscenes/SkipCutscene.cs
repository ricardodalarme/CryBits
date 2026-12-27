using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Cutscenes;

/// <summary>Stop watching the cutscene; the player ends where it would have left them.</summary>
[Command("rpg.cutscene_skip")]
public readonly partial record struct SkipCutscene;
