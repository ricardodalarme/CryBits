using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Messages;
using CryBits.Rendering.Map;
using CryBits.Rendering.Views;
using System.Collections.Immutable;

namespace CryBits.Client.Screens.Shared;

/// <summary>
/// The marks of the map the player stands on: what the server told, what the player's own screen shows, and
/// the mark the player put down.
/// </summary>
public sealed class MapMarkBook(ScreenContext context) : ScreenPart(context)
{
    private readonly List<MinimapMark> _marks = [];
    private ImmutableArray<MapMark> _told = [];
    private MapId _toldMap;
    private (MapId Map, WorldPosition At)? _own;
    private EntityKey _owner;

    /// <summary>The one of this window list.</summary>
    public static MapMarkBook Of(ScreenContext context) => context.Shared(static c => new MapMarkBook(c));

    /// <summary>Where the player's own mark is, if it is on the map the player stands on.</summary>
    public WorldPosition? Own => _own is { } own && own.Map == Context.World.CurrentMap ? own.At : null;

    /// <summary>
    /// Puts the player's own mark down, moves it, or takes it away when the place is within reach of it.
    /// </summary>
    /// <param name="at">A position on the current map.</param>
    /// <param name="reach">How close, in world units, counts as choosing the mark itself.</param>
    public void ToggleOwn(WorldPosition at, int reach)
    {
        ForgetAnotherCharacter();
        _own = Own is { } own && Math.Abs(own.X - at.X) <= reach && Math.Abs(own.Y - at.Y) <= reach
            ? null
            : (Context.World.CurrentMap, at);
        Context.Changed();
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

        if (Own is { } own)
        {
            _marks.Add(new MinimapMark(MinimapMarkKind.Own, own));
        }

        return _marks;
    }

    /// <summary>
    /// Forgets what the server told. It tells a new connection nothing when there is nothing to mark.
    /// </summary>
    public void Forget() => _told = [];

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised.Kind == ClientEventKind.MapMarks)
        {
            ForgetAnotherCharacter();
            _toldMap = raised.Map;
            _told = raised.Marks;
        }
    }

    // Marks belong to one character; signing in as another starts clean.
    private void ForgetAnotherCharacter()
    {
        if (_owner != Context.Player.Key)
        {
            _owner = Context.Player.Key;
            _told = [];
            _own = null;
        }
    }

    private static MinimapMarkKind KindOf(NpcDefinition npc, string? quest) => quest switch
    {
        "?" => MinimapMarkKind.QuestReady,
        "!" => MinimapMarkKind.QuestOffer,
        _ => npc.Shop is not null ? MinimapMarkKind.Shop : MinimapMarkKind.Friendly,
    };
}
