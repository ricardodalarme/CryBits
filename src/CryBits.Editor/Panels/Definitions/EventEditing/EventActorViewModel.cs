using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>Who the selected command is about, and how they move or change.</summary>
public sealed class EventActorViewModel : EventPartViewModel
{
    internal EventActorViewModel(EventDocument document)
        : base(document)
    {
        document.LineSelected += (_, _) => OnPropertyChanged(string.Empty);
    }

    // The order of the direction box; "towards" is offered only to a face command, last.
    private static readonly Direction[] Ways = [Direction.Up, Direction.Down, Direction.Left, Direction.Right];

    /// <summary>Whether the selected line moves or turns someone.</summary>
    public bool HasWho => Line is { IsHeader: false, Command: WalkCommand or FaceCommand };

    /// <summary>Who it moves; zero is the player.</summary>
    public int WhoIndex
    {
        get =>
            Line?.Command switch
            {
                WalkCommand walk => walk.Npc.IsEmpty ? 0 : Catalogs.Npcs.IndexOf(walk.Npc) + 1,
                FaceCommand face => face.Npc.IsEmpty ? 0 : Catalogs.Npcs.IndexOf(face.Npc) + 1,
                _ => -1,
            };
        set
        {
            if (
                Document.Loading
                || !HasWho
                || value < 0
                || value > Catalogs.Npcs.Length
                || value == WhoIndex
                || Line is not { } line
            )
            {
                return;
            }

            var npc = value == 0 ? default : Catalogs.Npcs[value - 1];
            EventCommand next = line.Command is WalkCommand walk
                ? walk with
                {
                    Npc = npc,
                }
                : (FaceCommand)line.Command with
                {
                    Npc = npc,
                };
            Replace(line.Block, line.Index, next, []);
        }
    }

    /// <summary>The directions of the selected walk or face command.</summary>
    public IReadOnlyList<string> WayChoices =>
        Line?.Command is FaceCommand
            ? ["Up", "Down", "Left", "Right", "Towards the other"]
            : ["Up", "Down", "Left", "Right"];

    /// <summary>Which way it walks or turns.</summary>
    public int WayIndex
    {
        get =>
            Line?.Command switch
            {
                WalkCommand walk => Array.IndexOf(Ways, walk.Direction),
                FaceCommand face => face.Direction == Direction.None
                    ? Ways.Length
                    : Array.IndexOf(Ways, face.Direction),
                _ => -1,
            };
        set
        {
            if (
                Document.Loading
                || !HasWho
                || (uint)value >= (uint)WayChoices.Count
                || value == WayIndex
                || Line is not { } line
            )
            {
                return;
            }

            var way = value < Ways.Length ? Ways[value] : Direction.None;
            EventCommand next = line.Command is WalkCommand walk
                ? walk with
                {
                    Direction = way,
                }
                : (FaceCommand)line.Command with
                {
                    Direction = way,
                };
            Replace(line.Block, line.Index, next, []);
        }
    }

    /// <summary>Whether the selected line walks.</summary>
    public bool HasTiles => Line is { IsHeader: false, Command: WalkCommand };

    /// <summary>How many tiles it walks.</summary>
    public int Tiles
    {
        get => Line?.Command is WalkCommand walk ? walk.Tiles : 1;
        set
        {
            if (!Document.Loading && value != Tiles && Line is { Command: WalkCommand walk } line && HasTiles)
            {
                Replace(line.Block, line.Index, walk with { Tiles = value }, []);
            }
        }
    }

    /// <summary>Whether the selected line shows a visual effect.</summary>
    public bool HasVisual => Line is { IsHeader: false, Command: VisualCommand };

    /// <summary>The effect shown.</summary>
    public int VisualIndex
    {
        get => Line?.Command is VisualCommand visual ? Catalogs.Visuals.IndexOf(visual.Visual) : -1;
        set
        {
            if (
                !Document.Loading
                && (uint)value < (uint)Catalogs.Visuals.Length
                && value != VisualIndex
                && Line is { IsHeader: false, Command: VisualCommand visual } line
            )
            {
                Replace(line.Block, line.Index, visual with { Visual = Catalogs.Visuals[value] }, []);
            }
        }
    }

    /// <summary>Where the effect plays.</summary>
    public int PlaceIndex
    {
        get =>
            Line?.Command is VisualCommand visual
                ? visual.AtEvent
                    ? 1
                    : visual.Npc.IsEmpty
                        ? 0
                        : Catalogs.Npcs.IndexOf(visual.Npc) + 2
                : -1;
        set
        {
            if (
                !Document.Loading
                && value >= 0
                && value < Catalogs.Npcs.Length + 2
                && value != PlaceIndex
                && Line is { IsHeader: false, Command: VisualCommand visual } line
            )
            {
                var next = visual with { AtEvent = value == 1, Npc = value < 2 ? default : Catalogs.Npcs[value - 2] };
                Replace(line.Block, line.Index, next, []);
            }
        }
    }

    /// <summary>Whether the selected line is about one kind of NPC.</summary>
    public bool HasNpc => Line is { IsHeader: false, Command: SpawnNpcCommand or RemoveNpcCommand or HideNpcCommand };

    /// <summary>The kind of NPC.</summary>
    public int NpcIndex
    {
        get =>
            Line?.Command switch
            {
                SpawnNpcCommand spawn => Catalogs.Npcs.IndexOf(spawn.Npc),
                RemoveNpcCommand remove => Catalogs.Npcs.IndexOf(remove.Npc),
                HideNpcCommand hide => Catalogs.Npcs.IndexOf(hide.Npc),
                _ => -1,
            };
        set
        {
            if (
                Document.Loading
                || !HasNpc
                || (uint)value >= (uint)Catalogs.Npcs.Length
                || value == NpcIndex
                || Line is not { } line
            )
            {
                return;
            }

            var npc = Catalogs.Npcs[value];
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
            if (!Document.Loading && HasCount && value != Count && Line is { Command: SpawnNpcCommand spawn } line)
            {
                Replace(line.Block, line.Index, spawn with { Count = value }, []);
            }
        }
    }

    /// <summary>Whether the selected line gives a look.</summary>
    public bool HasLook => Line is { IsHeader: false, Command: LookCommand };

    /// <summary>The look given.</summary>
    public int LookIndex
    {
        get => Line?.Command is LookCommand look ? Catalogs.Looks.IndexOf(look.Look) : -1;
        set
        {
            if (
                !Document.Loading
                && HasLook
                && (uint)value < (uint)Catalogs.Looks.Length
                && value != LookIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new LookCommand(Catalogs.Looks[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line gives or finishes a quest.</summary>
    public bool HasQuest => Line is { IsHeader: false, Command: QuestCommand };

    /// <summary>The quest.</summary>
    public int QuestIndex
    {
        get => Line?.Command is QuestCommand quest ? Catalogs.Quests.IndexOf(quest.Quest) : -1;
        set
        {
            if (
                !Document.Loading
                && HasQuest
                && (uint)value < (uint)Catalogs.Quests.Length
                && value != QuestIndex
                && Line is { Command: QuestCommand quest } line
            )
            {
                Replace(line.Block, line.Index, quest with { Quest = Catalogs.Quests[value] }, []);
            }
        }
    }

    /// <summary>Whether the selected line colours the name.</summary>
    public bool HasColor => Line is { IsHeader: false, Command: NameColorCommand };

    /// <summary>The colour as <c>#RRGGBB</c>, or empty for the usual one.</summary>
    public string NameColor
    {
        get => Line?.Command is NameColorCommand { Color: { } color } ? NameColors.Format(color) : string.Empty;
        set
        {
            if (Document.Loading || !HasColor || value is null || Line is not { } line)
            {
                return;
            }

            LookTint? color = null;
            if (!string.IsNullOrWhiteSpace(value))
            {
                if (!NameColors.TryParse(value, out var parsed))
                {
                    return;
                }

                color = parsed;
            }

            var next = new NameColorCommand(color);
            if (!next.Equals(line.Command))
            {
                Replace(line.Block, line.Index, next, []);
            }
        }
    }

    public IReadOnlyList<string> WhoChoices => Catalogs.WhoChoices;

    public IReadOnlyList<string> VisualChoices => Catalogs.VisualChoices;

    public IReadOnlyList<string> PlaceChoices => Catalogs.PlaceChoices;

    public IReadOnlyList<string> NpcChoices => Catalogs.NpcChoices;

    public IReadOnlyList<string> LookChoices => Catalogs.LookChoices;

    public IReadOnlyList<string> QuestChoices => Catalogs.QuestChoices;

    /// <summary>Whether the selected line changes the music.</summary>
    public bool HasMusic => Line is { IsHeader: false, Command: MusicCommand };

    /// <summary>The music chosen.</summary>
    public int MusicIndex
    {
        get =>
            Line?.Command is MusicCommand music
                ? (music.Music.IsEmpty ? 0 : Catalogs.Tracks.IndexOf(music.Music) + 1)
                : -1;
        set
        {
            if (
                !Document.Loading
                && HasMusic
                && value >= 0
                && value <= Catalogs.Tracks.Length
                && value != MusicIndex
                && Line is { } line
            )
            {
                Replace(
                    line.Block,
                    line.Index,
                    new MusicCommand(value == 0 ? AssetId.Empty : Catalogs.Tracks[value - 1]),
                    []
                );
            }
        }
    }

    public IReadOnlyList<string> MusicChoices => Catalogs.MusicChoices;
}
