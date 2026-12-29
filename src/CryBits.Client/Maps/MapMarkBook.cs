using System.Collections.Immutable;
using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Rendering.Map;

namespace CryBits.Client.Maps;

/// <summary>
/// The marks of the map the player stands on: what the server told and what
/// the player's own screen shows, and how much of the map is still under fog.
/// </summary>
public sealed class MapMarkBook(ScreenContext context, FogVersion fog) : ScreenPart(context)
{
    private readonly List<MinimapMark> _marks = [];
    private readonly Dictionary<(int X, int Y), string> _explored = [];
    private readonly FogVersion _fog = fog;
    private MapId _exploredMap;
    private ImmutableArray<MapMark> _told = [];
    private MapId _toldMap;
    private EntityKey _owner;

    /// <summary>Changes whenever what is explored changes, so a picture of the fog knows to redraw.</summary>
    public int FogVersion => _fog.Value;

    /// <summary>Whether the current map covers places the character has not been to.</summary>
    public bool HasFog =>
        Context.Content.Maps.TryGet(Context.World.CurrentMap, out var map) && map.Definition.Minimap.Fog;

    /// <summary>Whether a cell of the current map was explored. Cells are <see cref="ExploredCells"/>.</summary>
    public bool IsCellSeen(int cellX, int cellY)
    {
        ForgetAnotherCharacter();
        return !HasFog
            || (
                _exploredMap == Context.World.CurrentMap
                && _explored.TryGetValue((ExploredCells.ChunkOf(cellX), ExploredCells.ChunkOf(cellY)), out var chunk)
                && ExploredCells.IsSet(chunk, ExploredCells.IndexOf(cellX, cellY))
            );
    }

    /// <summary>Whether the place may be shown on the current map.</summary>
    public bool IsSeen(WorldPosition at) =>
        IsCellSeen(ExploredCells.CellOf(Tile(at.X)), ExploredCells.CellOf(Tile(at.Y)));

    /// <summary>What the server told about the map the player stands on.</summary>
    public ImmutableArray<MapMark> Told
    {
        get
        {
            ForgetAnotherCharacter();
            return _toldMap == Context.World.CurrentMap ? _told : [];
        }
    }

    /// <summary>Everything to mark on the current map. The list is reused by the next call.</summary>
    /// <param name="questMark">"?", "!" or empty for a kind of NPC.</param>
    public IReadOnlyList<MinimapMark> Collect(Func<ContentId<NpcDefinition>, string>? questMark)
    {
        ForgetAnotherCharacter();
        _marks.Clear();
        var map = Context.World.CurrentMap;
        var npcs = Context.Content.Definitions.Npcs;
        if (_toldMap == map)
        {
            foreach (var mark in _told)
            {
                var at = new WorldPosition(mark.X, mark.Y);
                switch (mark.Kind)
                {
                    case MapMarkKind.Party:
                        _marks.Add(new MinimapMark(MinimapMarkKind.Party, at));
                        break;
                    case MapMarkKind.Death:
                        _marks.Add(new MinimapMark(MinimapMarkKind.Death, at));
                        break;
                    case MapMarkKind.Character:
                        var id = new ContentId<NpcDefinition>(mark.Subject);
                        if (npcs.TryGet(id, out var npc))
                        {
                            _marks.Add(new MinimapMark(KindOf(npc, questMark?.Invoke(id)), at));
                        }

                        break;
                }
            }
        }

        // Monsters are only those already on screen nearby, and only when the game allows it.
        if (Context.Content.Rules.Map.ShowEnemies)
        {
            foreach (var entity in Context.World.Entities)
            {
                if (
                    entity.Npc is { } kind
                    && npcs.TryGet(kind, out var npc)
                    && !npc.IsLandmark
                    && !(entity.Vitals is { MaxHp: > 0, Hp: <= 0 })
                )
                {
                    _marks.Add(
                        new MinimapMark(npc.Boss ? MinimapMarkKind.Boss : MinimapMarkKind.Enemy, entity.Position.World)
                    );
                }
            }
        }

        return _marks;
    }

    internal void ShowMarks(MapMarksRaised marks)
    {
        ForgetAnotherCharacter();
        _toldMap = marks.Map;
        _told = marks.Marks;
        Context.Changed();
    }

    internal void ShowExplored(MapExploredRaised explored)
    {
        ForgetAnotherCharacter();
        if (_exploredMap != explored.Map)
        {
            _exploredMap = explored.Map;
            _explored.Clear();
        }

        foreach (var chunk in explored.Chunks)
        {
            _explored[(chunk.X, chunk.Y)] = chunk.Cells;
        }

        _fog.Next();
        Context.Changed();
    }

    private static int Tile(int units) => (units / WorldUnits.PerTile) - (units % WorldUnits.PerTile < 0 ? 1 : 0);

    // Marks belong to one character; signing in as another starts clean.
    private void ForgetAnotherCharacter()
    {
        if (_owner != Context.Player.Key)
        {
            _owner = Context.Player.Key;
            _told = [];
            _explored.Clear();
            _fog.Next();
        }
    }

    private static MinimapMarkKind KindOf(NpcDefinition npc, string? quest) =>
        quest switch
        {
            "?" => MinimapMarkKind.QuestReady,
            "!" => MinimapMarkKind.QuestOffer,
            _ => npc.Shop is not null ? MinimapMarkKind.Shop : MinimapMarkKind.Friendly,
        };
}
