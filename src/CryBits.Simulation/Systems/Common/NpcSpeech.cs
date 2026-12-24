using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Events;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Systems.Common;

/// <summary>What an NPC says to those nearby.</summary>
internal static class NpcSpeech
{
    private const int MaxLength = 80;

    /// <summary>Says a text in the local chat; an empty key says nothing.</summary>
    internal static void Say(in SystemContext context, World world, EntityHandle speaker, LocalizationKey key)
    {
        if (key.IsEmpty)
        {
            return;
        }

        var text = context.Content.Localization.TryGet(key, out var said) ? said : key.Value;
        context.Events?.Emit(new ChatMessageEvent(
            speaker,
            ChatChannel.Local,
            FixedString256.From(text.Length > MaxLength ? text[..MaxLength] : text),
            context.Tick.Tick));
    }
}
