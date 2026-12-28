using CryBits.Content.Maps;
using CryBits.Core.Math;
using CryBits.Editor.ViewModels;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The spawn tool: the kind and facing of the spawn a click places.</summary>
public sealed class MapSpawnTool : ViewModelBase
{
    /// <summary>The spawn kind the spawn tool stages.</summary>
    /// <remarks>
    /// An NPC spawn is authored through the NPC tool, which also writes the placement the mirror
    /// validation requires, so the spawn tool exposes only player and event spawns.
    /// </remarks>
    public SpawnKind Kind
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(KindIndex));
            }
        }
    } = SpawnKind.Player;

    /// <summary>The spawn facing the spawn tool stages.</summary>
    public Direction Facing
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(Summary));
                OnPropertyChanged(nameof(FacingIndex));
            }
        }
    } = Direction.Down;

    /// <summary>The spawn kind choices the picker shows.</summary>
    public static IReadOnlyList<SpawnKind> KindChoices { get; } = [SpawnKind.Player, SpawnKind.Event];

    /// <summary>The spawn kind choices exposed to the view.</summary>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public IReadOnlyList<SpawnKind> KindOptions => KindChoices;

    /// <summary>The selected spawn kind index.</summary>
    public int KindIndex
    {
        get => Math.Max(0, MapText.IndexOfChoice(KindChoices, Kind));
        set => Kind = KindChoices[Math.Clamp(value, 0, KindChoices.Count - 1)];
    }
#pragma warning restore CA1822

    /// <summary>The selected spawn facing index.</summary>
    public int FacingIndex
    {
        get => Math.Max(0, MapText.IndexOfChoice(MapText.Directions, Facing));
        set => Facing = MapText.Directions[Math.Clamp(value, 0, MapText.Directions.Count - 1)];
    }

    /// <summary>The spawn and facing the spawn tool will stage.</summary>
    public string Summary => FormattableString.Invariant($"spawn tool: {Kind} · facing {Facing}");

    /// <summary>The facing choices the picker shows.</summary>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public IReadOnlyList<Direction> DirectionOptions => MapText.Directions;
#pragma warning restore CA1822
}
