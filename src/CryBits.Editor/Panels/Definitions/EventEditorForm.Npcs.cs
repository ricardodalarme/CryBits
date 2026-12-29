using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions;

// The commands that bring, remove, hide and show NPCs.
public sealed partial class EventEditorForm
{
    /// <summary>The NPCs a command can bring, remove, hide or show.</summary>
    public IReadOnlyList<string> NpcChoices { get; private set; } = [];

    /// <summary>Whether the selected line is about one kind of NPC.</summary>
    public bool HasNpc => Line is { IsHeader: false, Command: SpawnNpcCommand or RemoveNpcCommand or HideNpcCommand };

    /// <summary>The kind of NPC.</summary>
    public int NpcIndex
    {
        get =>
            Line?.Command switch
            {
                SpawnNpcCommand spawn => _npcs.IndexOf(spawn.Npc),
                RemoveNpcCommand remove => _npcs.IndexOf(remove.Npc),
                HideNpcCommand hide => _npcs.IndexOf(hide.Npc),
                _ => -1,
            };
        set
        {
            if (_loading || !HasNpc || (uint)value >= (uint)_npcs.Length || value == NpcIndex || Line is not { } line)
            {
                return;
            }

            var npc = _npcs[value];
            EventCommand next = line.Command switch
            {
                SpawnNpcCommand spawn => spawn with { Npc = npc },
                HideNpcCommand hide => hide with { Npc = npc },
                _ => new RemoveNpcCommand(npc),
            };
            Replace(line.Block, line.Index, next, []);
        }
    }

    /// <summary>Whether the selected line brings NPCs.</summary>
    public bool HasCount => Line is { IsHeader: false, Command: SpawnNpcCommand };

    /// <summary>How many it brings.</summary>
    public int Count
    {
        get => Line?.Command is SpawnNpcCommand spawn ? spawn.Count : 1;
        set
        {
            if (!_loading && HasCount && value != Count && Line is { Command: SpawnNpcCommand spawn } line)
            {
                Replace(line.Block, line.Index, spawn with { Count = value }, []);
            }
        }
    }

    private ContentId<NpcDefinition> FirstNpc => _npcs.IsEmpty ? default : _npcs[0];

    private string NpcName(ContentId<NpcDefinition> npc) =>
        _npcs.IndexOf(npc) is var at && at >= 0 ? NpcChoices[at] : "a missing NPC";
}
