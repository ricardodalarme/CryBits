using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Social;

/// <summary>Make one of the game's gestures.</summary>
/// <param name="Emote">The gesture.</param>
[Command("rpg.emote_use", PerSecond = 3, WorksWhileDead = false)]
public readonly partial record struct UseEmote(ContentId<EmoteDefinition> Emote);
