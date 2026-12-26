using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Messages;
using CryBits.Rendering.Map;
using CryBits.Rendering.Views;
using System.Collections.Immutable;

namespace CryBits.Client.Maps;

/// <summary>
/// The marks of the map the player stands on: what the server told, the player's notes among them, and what
/// the player's own screen shows, and how much of the map is still under fog.
/// </summary>
public sealed class MapMarkBook(ScreenContext context) : ScreenPart(context)
{
    private readonly List<MinimapMark> _marks = [];
    private readonly Dictionary<(int X, int Y), string> _explored = [];
    private MapId _exploredMap;
    private ImmutableArray<MapMark> _told = [];
    private MapId _toldMap;
    private EntityKey _owner;

    /// <summary>The one of this window list.</summary>
    public static MapMarkBook Of(ScreenContext context) => context.Shared(static c => new MapMarkBook(c));

    /// <summary>Changes whenever what is explored changes, so a picture of the fog knows to redraw.</summary>
    public int FogVersion { get; private set; }

    /// <summary>Whether the current map covers places the character has not been to.</summary>
    public bool HasFog =>
        Context.Content.Maps.TryGet(Context.World.CurrentMap, out var map) && map.Definition.Minimap.Fog;

    /// <summary>Whether a cell of the current map was explored. Cells are <see cref="ExploredCells"/>.</summary>
    public bool IsCellSeen(int cellX, int cellY)
    {
        ForgetAnotherCharacter();
        return !HasFog
            || (_exploredMap == Context.World.CurrentMap
                && _explored.TryGetValue((ExploredCells.ChunkOf(cellX), ExploredCells.ChunkOf(cellY)), out var chunk)
                && ExploredCells.IsSet(chunk, ExploredCells.IndexOf(cellX, cellY)));
    }

    /// <summary>Whether the place may be shown on the current map.</summary>
    public bool IsSeen(WorldPosition at) => IsCellSeen(
        ExploredCells.CellOf(Tile(at.X)),
        ExploredCells.CellOf(Tile(at.Y)));

    /// <summary>What the server told about the map the player stands on.</summary>
    public ImmutableArray<MapMark> Told
    {
        get
        {
            ForgetAnotherCharacter();
            return _toldMap == Context.World.CurrentMap ? _told : [];
        }
    }

    /// <summary>
    /// Takes away the note within reach of a place, or writes a new one there. The server decides; the
    /// change shows when it answers.
    /// </summary>
    /// <param name="at">A position on the current map.</param>
    /// <param name="reach">How close, in world units, counts as choosing a note.</param>
    /// <param name="text">What a new note says.</param>
    public void ToggleNote(WorldPosition at, int reach, string text)
    {
        if (NoteNear(at, reach) is { } note)
        {
            Send(new SetMapNote(Context.World.CurrentMap.Value, note.X, note.Y, string.Empty, Remove: true));
        }
        else
        {
            AddNote(at, text);
        }
    }

    /// <summary>Writes a note at a place, replacing one already there.</summary>
    public void AddNote(WorldPosition at, string text)
    {
        var count = 0;
        foreach (MapMark mark in Told)
        {
            if (mark.Kind == MapMarkKind.Note && (mark.X != at.X || mark.Y != at.Y))
            {
                count++;
            }
        }

        if (count >= SetMapNote.MaxPerMap)
        {
            Context.Log.Announce(Context.Texts.Format(
                "ui.map.notes_full", "This map holds {0} notes. Remove one first.", SetMapNote.MaxPerMap));
            return;
        }

        Send(new SetMapNote(Context.World.CurrentMap.Value, at.X, at.Y, text, Remove: false));
    }

    /// <summary>The note closest to a place, if one is within reach.</summary>
    public MapMark? NoteNear(WorldPosition at, int reach)
    {
        MapMark? near = null;
        var best = long.MaxValue;
        foreach (MapMark mark in Told)
        {
            long dx = Math.Abs(mark.X - at.X);
            long dy = Math.Abs(mark.Y - at.Y);
            if (mark.Kind == MapMarkKind.Note && dx <= reach && dy <= reach && (dx * dx) + (dy * dy) < best)
            {
                best = (dx * dx) + (dy * dy);
                near = mark;
            }
        }

        return near;
    }

    /// <summary>Everything to mark on the current map. The list is reused by the next call.</summary>
    /// <param name="questMark">"?", "!" or empty for a kind of NPC.</param>
    public IReadOnlyList<MinimapMark> Collect(Func<ContentId<NpcDefinition>, string>? questMark)
    {
        ForgetAnotherCharacter();
        _marks.Clear();
        MapId map = Context.World.CurrentMap;
        var npcs = Context.Content.Definitions.Npcs;
        if (_toldMap == map)
        {
            foreach (MapMark mark in _told)
            {
                var at = new WorldPosition(mark.X, mark.Y);
                switch (mark.Kind)
                {
                    case MapMarkKind.Note:
                        _marks.Add(new MinimapMark(MinimapMarkKind.Own, at));
                        break;
                    case MapMarkKind.Party:
                        _marks.Add(new MinimapMark(MinimapMarkKind.Party, at));
                        break;
                    case MapMarkKind.Death:
                        _marks.Add(new MinimapMark(MinimapMarkKind.Death, at));
                        break;
                    case MapMarkKind.Character:
                        var id = new ContentId<NpcDefinition>(mark.Subject);
                        if (npcs.TryGet(id, out NpcDefinition? npc))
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
            foreach (ReplicaEntity entity in Context.World.Entities)
            {
                if (entity.Npc is { } kind
                    && npcs.TryGet(kind, out NpcDefinition? npc)
                    && !npc.IsLandmark
                    && !(entity.Vitals is { MaxHp: > 0, Hp: <= 0 }))
                {
                    _marks.Add(new MinimapMark(
                        npc.Boss ? MinimapMarkKind.Boss : MinimapMarkKind.Enemy,
                        entity.Position.World));
                }
            }
        }

        return _marks;
    }

    /// <summary>
    /// Forgets what the server told. It tells a new connection nothing when there is nothing to mark.
    /// </summary>
    public void Forget()
    {
        _told = [];
        _explored.Clear();
        FogVersion++;
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised.Kind == ClientEventKind.MapMarks)
        {
            ForgetAnotherCharacter();
            _toldMap = raised.Map;
            _told = raised.Marks;
            Context.Changed();
        }
        else if (raised.Kind == ClientEventKind.MapExplored)
        {
            ForgetAnotherCharacter();
            if (_exploredMap != raised.Map)
            {
                _exploredMap = raised.Map;
                _explored.Clear();
            }

            foreach (ExploredChunk chunk in raised.Chunks)
            {
                _explored[(chunk.X, chunk.Y)] = chunk.Cells;
            }

            FogVersion++;
            Context.Changed();
        }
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
            FogVersion++;
        }
    }

    private void Send(SetMapNote note) =>
        Context.Requests.Send(() => Context.Session.Commands.SendModuleCommandAsync(note));

    private static MinimapMarkKind KindOf(NpcDefinition npc, string? quest) => quest switch
    {
        "?" => MinimapMarkKind.QuestReady,
        "!" => MinimapMarkKind.QuestOffer,
        _ => npc.Shop is not null ? MinimapMarkKind.Shop : MinimapMarkKind.Friendly,
    };
}
