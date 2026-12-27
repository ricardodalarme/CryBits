using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Movement;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Camera;
using CryBits.Rendering.Cutscenes;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>Playing the cutscene the server says the player watches.</summary>
internal sealed partial class WorldView
{
    private const double SceneRate = CutsceneStage.TicksPerSecond;

    private CutsceneWatch _watch;
    private double _sceneTicks;
    private double _heardTo;
    private readonly List<ReplicaEntity> _puppets = [];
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

    // The player's own clock runs it, from the moment the server's word arrives until the server takes it back.
    private void FollowScene(double seconds)
    {
        var watch = _replica.TryGet(_player, out ReplicaEntity? self) && self.TryGet(out CutsceneWatch read)
            ? read
            : default;

        // Votes and health change while it plays; only another showing starts the clock again.
        if (watch.Cutscene != _watch.Cutscene || watch.Started != _watch.Started)
        {
            _watch = watch;
            _sceneTicks = 0;
            _heardTo = -1;
            SceneMusic = null;
            SceneSounds.Clear();
        }
        else
        {
            _sceneTicks += seconds * SceneRate;
        }

        Scene = watch.IsWatching
            && _content.Definitions.Get<CutsceneDefinition>().TryGet(watch.Cutscene, out var scene)
                ? scene
                : null;

        _puppets.Clear();
        _puppetCues.Clear();
        _replaced.Clear();
        _selfReplaced = false;
        SceneLine = null;
        if (Scene is null)
        {
            SceneMusic = null;
            return;
        }

        SceneLine = CutsceneStage.Line(Scene, _sceneTicks);
        foreach (var step in CutsceneStage.Heard(Scene, _heardTo, _sceneTicks))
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

        _heardTo = _sceneTicks;
        foreach (var actor in CutsceneStage.Actors(Scene, _sceneTicks))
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
            if (!_replica.TryGet(_player, out ReplicaEntity? self) || !self.TryGet(out Appearance worn))
            {
                return;
            }

            _selfReplaced = true;
            self.TryGet(out PlayerProfile profile);
            self.TryGet(out EquipmentState equipment);
            var components = ReplicaComponentSet.Of(
                new Position(map, actor.At, actor.Facing),
                new MovementState(0, MovementMode.Walk, 0, actor.Walking),
                worn, profile, equipment);
            _puppets.Add(ReplicaEntity.Puppet(key, EntityKind.Player, components, actor.Walked));
        }
        else
        {
            if (!_content.Definitions.Npcs.TryGet(actor.Npc, out var npc))
            {
                return;
            }

            if (actor.Replaces)
            {
                _replaced.Add(actor.Npc);
            }

            _puppets.Add(ReplicaEntity.NpcPuppet(key, npc, map, actor.At, actor.Facing, actor.Walking, actor.Walked));
        }

        if (CutsceneStage.Cue(actor, _animationTick, (int)TickRate) is { } cue)
        {
            _puppetCues[key] = cue;
        }
    }

    private bool HiddenByScene(ReplicaEntity entity) =>
        (_selfReplaced && entity.Key == _player) || (entity.Npc is { } kind && _replaced.Contains(kind));

    private WorldPosition SceneFocus(CutsceneDefinition scene, WorldPosition player) =>
        CutsceneStage.Camera(scene, _sceneTicks, player, step => Nearest(step.Npc, player));

    private WorldPosition? Nearest(ContentId<NpcDefinition> npc, WorldPosition from) =>
        _replica.Entities
            .Where(entity => entity.Npc is { } kind && kind == npc && entity.Vitals is not { MaxHp: > 0, Hp: <= 0 })
            .OrderBy(entity => entity.Position.World.DistanceSquared(from))
            .Select(entity => (WorldPosition?)Placement(entity))
            .FirstOrDefault();

    private CameraView SceneShake(CameraView camera)
    {
        if (Scene is not { } scene || !_visuals.Shakes)
        {
            return camera;
        }

        var (x, y) = CutsceneStage.Shake(scene, _sceneTicks);
        return new CameraView(
            camera.OriginX + (x * ArtPixel), camera.OriginY + (y * ArtPixel),
            camera.ZoomNumerator, camera.ZoomDenominator, camera.ViewportWidth, camera.ViewportHeight);
    }

    private void DrawScene(CutsceneDefinition scene, int width, int height)
    {
        var curtains = new DrawListBuilder();
        CutsceneStage.AddCurtains(
            curtains, scene, _sceneTicks, width, height,
            id => _content.Assets.TryGet(id, out var image) ? (image.Width, image.Height) : null,
            Game.Display.WorldScale(width, height, _content.Rules.TileSize));
        _renderer.Draw(curtains.Build(), new CameraView(0, 0, 1, 1, width, height));

        var scale = Game.Display.InterfaceScale(width, height) * 2;
        var titles = new DrawListBuilder();
        CutsceneStage.AddTitles(
            titles, scene, _sceneTicks, width / scale, height / scale, FontPage, _fontHeight,
            key => SceneWords(key));
        _renderer.Draw(titles.Build(), new CameraView(0, 0, scale, 1, width, height));
    }

    /// <summary>A text of a scene, with the watcher's name put in.</summary>
    public string SceneWords(CryBits.Content.Localization.LocalizationKey key)
    {
        var name = _replica.TryGet(_player, out ReplicaEntity? self) && self.Profile is { } profile
            ? profile.Name
            : string.Empty;
        return Localized(key).Replace("{name}", name, StringComparison.Ordinal);
    }
}
