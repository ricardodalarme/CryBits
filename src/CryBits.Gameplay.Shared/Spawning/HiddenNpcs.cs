using System.Runtime.CompilerServices;
using CryBits.Content.Definitions.Npcs;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Spawning;

/// <summary>
/// The kinds of NPC events have hidden from one player. That player is not told of them, cannot harm them or
/// talk to them, and they do not notice the player. Everyone else is unaffected.
/// </summary>
[Component("rpg.hidden_npcs")]
public struct HiddenNpcs
{
    /// <summary>The most kinds one player can have hidden.</summary>
    public const int Capacity = 32;

#pragma warning disable IDE0032 // _count must keep its field position in the component layout.
    private int _count;
#pragma warning restore IDE0032
    private Entries _entries;

    /// <summary>How many kinds are hidden.</summary>
    public readonly int Count => _count;

    /// <summary>Whether a kind is hidden.</summary>
    public readonly bool Contains(ContentId<NpcDefinition> npc)
    {
        for (var index = 0; index < _count; index++)
        {
            if (_entries[index] == npc.Value)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Hides one more kind; <see langword="false"/> when <see cref="Capacity"/> are hidden.</summary>
    public bool TryHide(ContentId<NpcDefinition> npc)
    {
        if (Contains(npc))
        {
            return true;
        }

        if (_count == Capacity)
        {
            return false;
        }

        _entries[_count++] = npc.Value;
        return true;
    }

    /// <summary>Shows a kind again.</summary>
    public void Show(ContentId<NpcDefinition> npc)
    {
        for (var index = 0; index < _count; index++)
        {
            if (_entries[index] == npc.Value)
            {
                _entries[index] = _entries[--_count];
                _entries[_count] = Guid.Empty;
                return;
            }
        }
    }

    [InlineArray(Capacity)]
    private struct Entries
    {
        private Guid _element;
    }
}
