using CryBits.Content.Definitions.Events;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    /// <summary>Whether the selected line moves or turns someone.</summary>
    public bool HasWho => Line is { IsHeader: false, Command: WalkCommand or FaceCommand };

    /// <summary>Who it moves; zero is the player.</summary>
    public int WhoIndex
    {
        get =>
            Line?.Command switch
            {
                WalkCommand walk => walk.Npc.IsEmpty ? 0 : _npcs.IndexOf(walk.Npc) + 1,
                FaceCommand face => face.Npc.IsEmpty ? 0 : _npcs.IndexOf(face.Npc) + 1,
                _ => -1,
            };
        set
        {
            if (_loading || !HasWho || value < 0 || value > _npcs.Length || value == WhoIndex || Line is not { } line)
            {
                return;
            }

            var npc = value == 0 ? default : _npcs[value - 1];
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
                _loading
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
            if (!_loading && value != Tiles && Line is { Command: WalkCommand walk } line && HasTiles)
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
        get => Line?.Command is VisualCommand visual ? _visuals.IndexOf(visual.Visual) : -1;
        set
        {
            if (
                !_loading
                && (uint)value < (uint)_visuals.Length
                && value != VisualIndex
                && Line is { IsHeader: false, Command: VisualCommand visual } line
            )
            {
                Replace(line.Block, line.Index, visual with { Visual = _visuals[value] }, []);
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
                        : _npcs.IndexOf(visual.Npc) + 2
                : -1;
        set
        {
            if (
                !_loading
                && value >= 0
                && value < _npcs.Length + 2
                && value != PlaceIndex
                && Line is { IsHeader: false, Command: VisualCommand visual } line
            )
            {
                var next = visual with { AtEvent = value == 1, Npc = value < 2 ? default : _npcs[value - 2] };
                Replace(line.Block, line.Index, next, []);
            }
        }
    }
}
