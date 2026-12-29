using System.Collections.Immutable;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>What a step of a cutscene does, as the editor offers it.</summary>
internal enum CutsceneStepKind
{
    Camera,
    Zoom,
    Shake,
    Fade,
    Bars,
    Title,
    Dialogue,
    Picture,
    Music,
    Sound,
    Appear,
    Walk,
    Turn,
    Animate,
    Emote,
    Leave,
    Other,
}

/// <summary>One editable step of a cutscene: a row holds the fields of every kind and shows those of its own.</summary>
internal sealed record CutsceneStepRow
{
    public CutsceneStepKind Kind { get; init; }

    /// <summary>
    /// The authored step. Taking it up also takes its texts, so their keys stay with the step when rows move.
    /// </summary>
    public CutsceneStep? Original
    {
        get;
        init
        {
            field = value;
            Heading = value is TitleStep title ? title.Text : default;
            Subtitle = value is TitleStep under ? under.Subtitle : default;
            Speaker = value is DialogueStep said ? said.Speaker : default;
            Line = value is DialogueStep line ? line.Text : default;
        }
    }

    public int At { get; init; }

    public int Duration { get; init; }

    public CameraFocus Focus { get; init; }

    public string Actor { get; init; } = string.Empty;

    public ContentId<NpcDefinition>? Npc { get; init; }

    public int TileX { get; init; }

    public int TileY { get; init; }

    public Direction Facing { get; init; } = Direction.Down;

    public bool Replaces { get; init; } = true;

    public ActorAnimation Animation { get; init; }

    public string Emote { get; init; } = string.Empty;

    public bool Out { get; init; }

    public bool Hide { get; init; }

    public int Percent { get; init; } = 100;

    public int Pixels { get; init; } = 3;

    public LocalizationKey Heading { get; init; }

    public LocalizationKey Subtitle { get; init; }

    public LocalizationKey Speaker { get; init; }

    public LocalizationKey Line { get; init; }

    public AssetId? Picture { get; init; }

    public int X { get; init; } = 500;

    public int Y { get; init; } = 500;

    public bool Moves { get; init; }

    public int ToX { get; init; } = 500;

    public int ToY { get; init; } = 500;

    public int Fade { get; init; }

    public AssetId? Music { get; init; }

    public AssetId? Sound { get; init; }

    public static ImmutableArray<CutsceneStepRow> From(ImmutableArray<CutsceneStep> steps) =>
        steps.IsDefaultOrEmpty ? [] : [.. steps.Select(From)];

    public static ImmutableArray<CutsceneStep> Build(IEnumerable<CutsceneStepRow> rows)
    {
        var built = rows.Select(Build).ToImmutableArray();
        // Records compare arrays by reference, so an empty list must be the shared empty array.
        return built.IsEmpty ? [] : built;
    }

    private static CutsceneStepRow From(CutsceneStep step)
    {
        var row = new CutsceneStepRow
        {
            Original = step,
            At = step.At,
            Duration = step.Duration,
        };
        if (step is ActorStep acting)
        {
            row = row with { Actor = acting.Actor };
        }

        return step switch
        {
            CameraStep s => row with
            {
                Kind = CutsceneStepKind.Camera,
                Focus = s.Focus,
                Npc = s.Npc.IsEmpty ? null : s.Npc,
                TileX = s.Tile.X,
                TileY = s.Tile.Y,
                Actor = s.Actor,
            },
            ZoomStep s => row with { Kind = CutsceneStepKind.Zoom, Percent = s.Percent },
            ShakeStep s => row with { Kind = CutsceneStepKind.Shake, Pixels = s.Pixels },
            FadeStep s => row with { Kind = CutsceneStepKind.Fade, Out = s.Out },
            BarsStep s => row with { Kind = CutsceneStepKind.Bars, Hide = s.Hide },
            TitleStep => row with { Kind = CutsceneStepKind.Title },
            DialogueStep => row with { Kind = CutsceneStepKind.Dialogue },
            PictureStep s => row with
            {
                Kind = CutsceneStepKind.Picture,
                Picture = s.Picture.IsEmpty ? null : s.Picture,
                X = s.X,
                Y = s.Y,
                Moves = s.ToX is not null || s.ToY is not null,
                ToX = s.ToX ?? s.X,
                ToY = s.ToY ?? s.Y,
                Percent = s.Percent,
                Fade = s.Fade,
            },
            MusicStep s => row with { Kind = CutsceneStepKind.Music, Music = s.Music.IsEmpty ? null : s.Music },
            SoundStep s => row with { Kind = CutsceneStepKind.Sound, Sound = s.Sound.IsEmpty ? null : s.Sound },
            AppearStep s => row with
            {
                Kind = CutsceneStepKind.Appear,
                Npc = s.Npc.IsEmpty ? null : s.Npc,
                TileX = s.Tile.X,
                TileY = s.Tile.Y,
                Facing = s.Facing,
                Replaces = s.Replaces,
            },
            ActorWalkStep s => row with { Kind = CutsceneStepKind.Walk, TileX = s.Tile.X, TileY = s.Tile.Y },
            TurnStep s => row with { Kind = CutsceneStepKind.Turn, Facing = s.Facing },
            AnimateStep s => row with { Kind = CutsceneStepKind.Animate, Animation = s.Animation },
            EmoteStep s => row with { Kind = CutsceneStepKind.Emote, Emote = s.Emote },
            LeaveStep => row with { Kind = CutsceneStepKind.Leave },
            _ => row with { Kind = CutsceneStepKind.Other },
        };
    }

    private static CutsceneStep Build(CutsceneStepRow row)
    {
        var tile = new TilePosition(row.TileX, row.TileY);
        var actor = row.Actor.Trim();
        var step = row.Kind switch
        {
            CutsceneStepKind.Camera => new CameraStep
            {
                Focus = row.Focus,
                Npc = row.Focus == CameraFocus.Npc ? row.Npc ?? default : default,
                Tile = row.Focus == CameraFocus.Tile ? tile : default,
                Actor = row.Focus == CameraFocus.Actor ? actor : string.Empty,
            },
            CutsceneStepKind.Zoom => new ZoomStep { Percent = row.Percent },
            CutsceneStepKind.Shake => new ShakeStep { Pixels = row.Pixels },
            CutsceneStepKind.Fade => new FadeStep { Out = row.Out },
            CutsceneStepKind.Bars => new BarsStep { Hide = row.Hide },
            CutsceneStepKind.Title => new TitleStep { Text = row.Heading, Subtitle = row.Subtitle },
            CutsceneStepKind.Dialogue => new DialogueStep { Speaker = row.Speaker, Text = row.Line },
            CutsceneStepKind.Picture => new PictureStep
            {
                Picture = row.Picture ?? default,
                X = row.X,
                Y = row.Y,
                ToX = row.Moves ? row.ToX : null,
                ToY = row.Moves ? row.ToY : null,
                Percent = row.Percent,
                Fade = row.Fade,
            },
            CutsceneStepKind.Music => new MusicStep { Music = row.Music ?? default },
            CutsceneStepKind.Sound => new SoundStep { Sound = row.Sound ?? default },
            CutsceneStepKind.Appear => new AppearStep
            {
                Actor = actor,
                Npc = row.Npc ?? default,
                Tile = tile,
                Facing = row.Facing,
                Replaces = row.Replaces,
            },
            CutsceneStepKind.Walk => new ActorWalkStep { Actor = actor, Tile = tile },
            CutsceneStepKind.Turn => new TurnStep { Actor = actor, Facing = row.Facing },
            CutsceneStepKind.Animate => new AnimateStep { Actor = actor, Animation = row.Animation },
            CutsceneStepKind.Emote => new EmoteStep { Actor = actor, Emote = row.Emote.Trim() },
            CutsceneStepKind.Leave => new LeaveStep { Actor = actor },
            // A step a module added keeps its own fields; only its time moves here.
            _ => row.Original ?? new FadeStep(),
        };
        return step with { At = Math.Max(0, row.At), Duration = Math.Max(0, row.Duration) };
    }
}
