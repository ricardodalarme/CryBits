using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;
using System.Collections.ObjectModel;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The NPC the NPC tool places, chosen from the NPCs of the game.</summary>
public sealed class MapNpcPicker : ViewModelBase
{
    private readonly MapDraft _draft;

    internal MapNpcPicker(MapDraft draft) => _draft = draft;

    private readonly ObservableCollection<string> _npcChoices = [];
    private ImmutableArray<ContentId<NpcDefinition>> _npcIds = [];
    private int _selectedNpcIndex;

    /// <summary>The NPC picker labels.</summary>
    public IReadOnlyList<string> Choices => _npcChoices;

    /// <summary>The selected NPC index in <see cref="Choices"/>.</summary>
    public int SelectedIndex
    {
        get => _selectedNpcIndex;
        set => SetProperty(ref _selectedNpcIndex, Math.Clamp(value, 0, Math.Max(0, _npcIds.Length - 1)));
    }

    /// <summary>The selected NPC identity, or <see langword="null"/> when the draft has no NPCs.</summary>
    public ContentId<NpcDefinition>? Selected =>
        _selectedNpcIndex >= 0 && _selectedNpcIndex < _npcIds.Length
            ? _npcIds[_selectedNpcIndex]
            : null;

    internal void Rebuild()
    {
        _npcIds = [.. _draft.Definitions.Npcs.Items.Select(static npc => npc.Id)];
        _npcChoices.Clear();
        foreach (ContentId<NpcDefinition> npc in _npcIds)
        {
            _npcChoices.Add(_draft.Definitions.Npcs.TryGet(npc, out var definition)
                ? _draft.Text(definition.Name)
                : MapText.Short(npc.Value));
        }

        OnPropertyChanged(nameof(SelectedIndex));
    }

    internal void Clear()
    {
        _npcChoices.Clear();
        _npcIds = [];
    }
}
