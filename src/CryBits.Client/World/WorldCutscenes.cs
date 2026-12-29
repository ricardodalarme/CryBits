using CryBits.Client.Settings;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Camera;
using CryBits.Rendering.Cutscenes;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>The cutscene being watched: its clock, puppets, curtains, titles, sounds and camera focus.</summary>
internal sealed class WorldCutscenes(WorldView view)
{
    private const double SceneRate = CutsceneStage.TicksPerSecond;

    private CutsceneWatch _watch;
    internal double SceneTicks { get; private set; }
    private double _heardTo;
    internal List<ReplicaEntity> Puppets { get; } = [];
    private readonly Dictionary<EntityKey, CharacterAnimationCue> _puppetCues = [];
    private readonly Dictionary<string, EntityKey> _puppetKeys = [];
    private readonly HashSet<ContentId<NpcDefinition>> _replaced = [];
    private bool _selfReplaced;

    /// <summary>The scene being watched, or <see langword="null"/>.</summary>
    public CutsceneDefinition? Scene { get; private set; }

    /// <summary>The line someone says in the scene now.</summary>
    public DialogueStep? SceneLine { get; private set; }

    /// <summary>The sounds the scene plays, until they are taken.</summary>
    public List<AssetId> SceneSounds { get; } = [];

    /// <summary>The music the scene put in place of the map's, or <see langword="null"/>.</summary>
    public AssetId? SceneMusic { get; private set; }

    internal CharacterAnimationCue? PuppetCue(EntityKey key) =>
        _puppetCues.TryGetValue(key, out var acting) ? acting : null;

    internal bool Hidden(ReplicaEntity entity) =>
        (_selfReplaced && entity.Key == view.PlayerKey) || (entity.Npc is { } kind && _replaced.Contains(kind));

    internal WorldPosition Focus(CutsceneDefinition scene, WorldPosition player) =>
        CutsceneStage.Camera(scene, SceneTicks, player, step => Nearest(step.Npc, player));

    internal CameraView Shake(CameraView camera)
    {
        if (Scene is not { } scene || !view.Effects.Visuals.Shakes)
        {
            return camera;
        }

        var (x, y) = CutsceneStage.Shake(scene, SceneTicks);
        return x == 0 && y == 0
            ? camera
            : view.OverMap(camera, new WorldPosition(x * view.ArtPixel, y * view.ArtPixel));
    }

    // The player's own clock runs it, from the moment the server's word arrives until the server takes it back.
    internal void Follow(double seconds)
    {
        var watch =
            view.Replica.TryGet(view.PlayerKey, out var self) && self.TryGet(out CutsceneWatch read) ? read : default;

        // Votes and health change while it plays; only another showing starts the clock again.
        if (watch.Cutscene != _watch.Cutscene || watch.Started != _watch.Started)
        {
            _watch = watch;
            SceneTicks = 0;
            _heardTo = -1;
            SceneMusic = null;
            SceneSounds.Clear();
        }
        else
        {
            SceneTicks += seconds * SceneRate;
        }

        Scene =
            watch.IsWatching && view.Content.Definitions.Get<CutsceneDefinition>().TryGet(watch.Cutscene, out var scene)
                ? scene
                : null;

        Puppets.Clear();
        _puppetCues.Clear();
        _replaced.Clear();
        _selfReplaced = false;
        SceneLine = null;
        if (Scene is null)
        {
            SceneMusic = null;
            return;
        }

        SceneLine = CutsceneStage.Line(Scene, SceneTicks);
        foreach (var step in CutsceneStage.Heard(Scene, _heardTo, SceneTicks))
        {
            if (step is SoundStep sound)
            {
                SceneSounds.Add(sound.Sound);
            }
            else if (step is MusicStep music)
            {
                SceneMusic = music.Music;
            }
        }

        _heardTo = SceneTicks;
        foreach (var actor in CutsceneStage.Actors(Scene, SceneTicks))
        {
            Stage(actor, watch.Map);
        }
    }

    private void Stage(in ActorPose actor, MapId map)
    {
        if (!_puppetKeys.TryGetValue(actor.Name, out var key))
        {
            key = new EntityKey(Guid.NewGuid());
            _puppetKeys[actor.Name] = key;
        }

        if (actor.Npc.IsEmpty)
        {
            if (!view.Replica.TryGet(view.PlayerKey, out var self) || !self.TryGet(out Appearance worn))
            {
                return;
            }

            _selfReplaced = true;
            self.TryGet(out PlayerProfile profile);
            self.TryGet(out EquipmentState equipment);
            var components = ReplicaComponentSet.Of(
                new Position(map, actor.At, actor.Facing),
                new MovementState(0, MovementMode.Walk, 0, actor.Walking),
                worn,
                profile,
                equipment
            );
            Puppets.Add(ReplicaEntity.Puppet(key, EntityKind.Player, components, actor.Walked));
        }
        else
        {
            if (!view.Content.Definitions.Npcs.TryGet(actor.Npc, out var npc))
            {
                return;
            }

            if (actor.Replaces)
            {
                _replaced.Add(actor.Npc);
            }

            Puppets.Add(ReplicaEntity.NpcPuppet(key, npc, map, actor.At, actor.Facing, actor.Walking, actor.Walked));
        }

        if (CutsceneStage.Cue(actor, view.AnimationTick, view.TickRate) is { } cue)
        {
            _puppetCues[key] = cue;
        }
    }

    private WorldPosition? Nearest(ContentId<NpcDefinition> npc, WorldPosition from) =>
        view
            .Replica.Entities.Where(entity =>
                entity.Npc is { } kind && kind == npc && entity.Vitals is not { MaxHp: > 0, Hp: <= 0 }
            )
            .OrderBy(entity => entity.Position.World.DistanceSquared(from))
            .Select(entity => (WorldPosition?)view.Placement(entity))
            .FirstOrDefault();

    internal void Draw(CutsceneDefinition scene, int width, int height)
    {
        var content = view.Content;
        var curtains = new DrawListBuilder();
        CutsceneStage.AddCurtains(
            curtains,
            scene,
            SceneTicks,
            width,
            height,
            id => content.Assets.TryGet(id, out var image) ? (image.Width, image.Height) : null,
            Display.WorldScale(width, height, content.Rules.TileSize)
        );
        view.Renderer.Draw(curtains.Build(), new CameraView(0, 0, 1, 1, width, height));

        var scale = Display.InterfaceScale(width, height) * 2;
        var titles = new DrawListBuilder();
        CutsceneStage.AddTitles(
            titles,
            scene,
            SceneTicks,
            width / scale,
            height / scale,
            WorldView.FontPage,
            view.FontHeight,
            Words
        );
        view.Renderer.Draw(titles.Build(), new CameraView(0, 0, scale, 1, width, height));
    }

    /// <summary>A text of a scene, with the watcher's name put in.</summary>
    public string Words(LocalizationKey key)
    {
        var name =
            view.Replica.TryGet(view.PlayerKey, out var self) && self.Profile is { } profile
                ? profile.Name
                : string.Empty;
        return view.Localized(key).Replace("{name}", name, StringComparison.Ordinal);
    }
}
