using System.Buffers.Binary;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Atmosphere;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Effects;

/// <summary>Finds where a character is now, or <see langword="null"/> when it is gone.</summary>
/// <param name="subject">The character.</param>
public delegate VisualAnchors? VisualLocator(EntityKey subject);

/// <summary>The visual effects that are playing.</summary>
public sealed class VisualStage
{
    /// <summary>
    /// The most effects playing at once. A new one takes the place of the least important: others' before
    /// the viewer's, then by priority, then the oldest.
    /// </summary>
    public const int Capacity = 128;

    /// <summary>The most particles of all effects drawn at once; the least important effects lose theirs first.</summary>
    public const int ParticleBudget = 2_000;

    /// <summary>The most particles of other characters' effects when the player asked for fewer.</summary>
    public const int FewerBudget = 500;

    // Two and a half tiles, and then eight tiles for every second.
    private const int JumpUnits = 5 * WorldUnits.PerTile / 2;

    private const int RunUnitsPerSecond = 8 * WorldUnits.PerTile;

    // A light comes and goes slowly, however short its effect says it is, so that no run of effects can
    // strobe a dark place: up and down again takes at least as long as the gap between flashes.
    private const int LightRiseMs = 300;

    private const int LightFallMs = 900;

    private readonly List<Playing> _playing = [];

    // Kept apart from the effects: one that makes room for another must not switch its light off.
    private readonly List<Glow> _glows = [];

    /// <summary>Keeps the flashes of effects apart from each other and from lightning.</summary>
    public FlashGate Gate { get; init; } = new();

    /// <summary>The character of the player looking. Only effects on it shake and flash the screen.</summary>
    public EntityKey Viewer { get; set; }

    /// <summary>Whether flashes are a faint tint that does not pulse, and glows are dimmer.</summary>
    public bool ReduceFlashing { get; set; }

    /// <summary>Whether effects on other characters draw fewer particles.</summary>
    public bool LessEffects { get; set; }

    /// <summary>Whether the screen may shake.</summary>
    public bool Shakes { get; set; } = true;

    /// <summary>How many effects are playing.</summary>
    public int Count => _playing.Count;

    /// <summary>The scatter of an effect, the same on every computer that is told the same place and tick.</summary>
    /// <param name="at">Where it starts.</param>
    /// <param name="tick">When the server showed it.</param>
    public static uint SeedFor(WorldPosition at, ulong tick) =>
        ArtMath.Scramble(ArtMath.Scramble(ArtMath.Scramble((uint)at.X) ^ (uint)at.Y) ^ (uint)tick);

    /// <summary>Starts an effect.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="seed">Gives this play its own scatter.</param>
    /// <param name="subject">The character it is on, or <see cref="EntityKey.Empty"/> for a place.</param>
    /// <param name="at">Where it starts.</param>
    /// <param name="source">The character who did it, for beams, or <see cref="EntityKey.Empty"/>.</param>
    /// <param name="sourceAt">Where that character is.</param>
    public void Start(
        VisualEffectDefinition effect,
        uint seed,
        EntityKey subject,
        in VisualAnchors at,
        EntityKey source = default,
        VisualAnchors? sourceAt = null
    )
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (effect.DurationMs <= 0)
        {
            return;
        }

        var started = new Playing(effect, seed, subject, at)
        {
            Now = at,
            Source = source,
            From = sourceAt is { } start ? new VisualSource(start, start) : null,
        };
        if (!MakeRoom(started, evictEqual: true))
        {
            return;
        }

        _playing.Add(started);

        // A full list drops the new light and never one that is shining.
        if (effect.LightRadius > 0 && _glows.Count < Capacity)
        {
            _glows.Add(new Glow(effect, subject, at.Center) { AgeMs = -effect.LightStartMs });
        }
    }

    /// <summary>
    /// Keeps a lasting effect playing. Call it every frame for as long as the thing lasts, then
    /// <see cref="ReleaseUnheld"/>. A lasting effect never shakes or flashes the screen.
    /// </summary>
    /// <param name="key">Which lasting effect this is.</param>
    /// <param name="effect">The effect, played over and over.</param>
    /// <param name="at">Where it is now.</param>
    /// <param name="driftX">How far right it moves every millisecond, so that a trail stays behind.</param>
    /// <param name="driftY">How far down it moves every millisecond.</param>
    /// <returns>Whether it is playing; there may be no room for it.</returns>
    public bool Hold(
        in VisualHoldKey key,
        VisualEffectDefinition effect,
        in VisualAnchors at,
        double driftX = 0,
        double driftY = 0
    )
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (effect.DurationMs <= 0)
        {
            return false;
        }

        foreach (var playing in _playing)
        {
            if (playing.Key == key && playing.StopMs == double.PositiveInfinity)
            {
                playing.Held = true;
                playing.Now = at;
                playing.DriftX = driftX;
                playing.DriftY = driftY;
                foreach (var glow in _glows)
                {
                    if (glow.Key == key)
                    {
                        glow.At = at.Center;
                    }
                }

                return true;
            }
        }

        var started = new Playing(effect, SeedFor(key), key.Owner, at)
        {
            Now = at,
            Key = key,
            Held = true,
            DriftX = driftX,
            DriftY = driftY,
        };
        // Lasting effects never push each other out, or they would start over every frame.
        if (!MakeRoom(started, evictEqual: false))
        {
            return false;
        }

        _playing.Add(started);
        if (effect.LightRadius > 0 && _glows.Count < Capacity)
        {
            _glows.Add(new Glow(effect, key.Owner, at.Center) { AgeMs = -effect.LightStartMs, Key = key });
        }

        return true;
    }

    /// <summary>Stops the lasting effects that were not held since the last call; their pieces finish.</summary>
    public void ReleaseUnheld()
    {
        foreach (var playing in _playing)
        {
            if (playing.Key is null || playing.StopMs != double.PositiveInfinity)
            {
                continue;
            }

            if (!playing.Held)
            {
                playing.StopMs = playing.AgeMs;
                foreach (var glow in _glows)
                {
                    if (glow.Key == playing.Key)
                    {
                        glow.Release();
                    }
                }
            }

            playing.Held = false;
        }
    }

    private static uint SeedFor(in VisualHoldKey key)
    {
        Span<byte> bytes = stackalloc byte[16];
        _ = key.Cause.TryWriteBytes(bytes);
        return ArtMath.Scramble(BinaryPrimitives.ReadUInt32LittleEndian(bytes) ^ (uint)key.Serial);
    }

    private bool MakeRoom(Playing coming, bool evictEqual)
    {
        if (_playing.Count < Capacity)
        {
            return true;
        }

        var least = 0;
        for (var index = 1; index < _playing.Count; index++)
        {
            if (Rank(_playing[index]) < Rank(_playing[least]))
            {
                least = index;
            }
        }

        var difference = Rank(_playing[least]) - Rank(coming);
        if (difference > 0 || (difference == 0 && !evictEqual))
        {
            return false;
        }

        // A lasting effect takes its light with it, or nothing would ever put the light out.
        if (_playing[least].Key is { } evicted)
        {
            foreach (var glow in _glows)
            {
                if (glow.Key == evicted)
                {
                    glow.Release();
                }
            }
        }

        _playing.RemoveAt(least);
        return true;
    }

    /// <summary>Stops every effect.</summary>
    public void Clear()
    {
        _playing.Clear();
        _glows.Clear();
    }

    /// <summary>Moves the effects on in time and drops the finished ones.</summary>
    /// <param name="seconds">Time since the last call.</param>
    /// <param name="locate">Where a character is now.</param>
    public void Advance(double seconds, VisualLocator locate)
    {
        ArgumentNullException.ThrowIfNull(locate);
        AdvanceGlows(seconds, locate);
        for (var index = _playing.Count - 1; index >= 0; index--)
        {
            var playing = _playing[index];
            playing.AgeMs += Math.Max(0, seconds) * 1000;
            if (playing.Key is not null)
            {
                // Held effects are placed by whoever holds them; released ones finish where they are.
                if (playing.AgeMs - playing.StopMs >= playing.Effect.DurationMs)
                {
                    _playing.RemoveAt(index);
                }

                continue;
            }

            if (playing.AgeMs >= playing.Effect.DurationMs)
            {
                _playing.RemoveAt(index);
                continue;
            }

            // Someone who warped or came back to life elsewhere is left behind, so nothing stretches after them.
            if (!playing.Left && playing.Subject != EntityKey.Empty && locate(playing.Subject) is { } now)
            {
                if (Jumped(playing.Now, now, seconds))
                {
                    playing.Left = true;
                    playing.From = null;
                }
                else
                {
                    playing.Now = now;
                }
            }

            if (playing.From is { } shown && playing.Source != EntityKey.Empty && locate(playing.Source) is { } there)
            {
                playing.From = Jumped(shown.Now, there, seconds) ? null : shown with { Now = there };
            }
        }
    }

    // Farther than anyone walks, runs or dashes in this time.
    private static bool Jumped(in VisualAnchors from, in VisualAnchors to, double seconds)
    {
        var limit = JumpUnits + (long)(Math.Max(0, seconds) * RunUnitsPerSecond);
        long x = to.Feet.X - from.Feet.X;
        long y = to.Feet.Y - from.Feet.Y;
        return (x * x) + (y * y) > limit * limit;
    }

    /// <summary>Appends every playing effect that can be seen.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    /// <param name="assets">Gives the size of each picture.</param>
    /// <param name="view">What is on screen, in world units; effects that cannot reach it are not drawn.</param>
    public void Draw(DrawListBuilder into, int pixel, AssetCatalog? assets = null, RectF? view = null)
    {
        var left = ParticleBudget;
        var fewer = FewerBudget;
        // Most important first, newest first within that: they are what must not lose particles.
        for (var rank = MaxRank; rank >= 0; rank--)
        {
            for (var index = _playing.Count - 1; index >= 0; index--)
            {
                var playing = _playing[index];
                if (Rank(playing) != rank || (view is { } screen && !playing.CanReach(screen, pixel, assets)))
                {
                    continue;
                }

                var reduced = LessEffects && !IsViewers(playing);
                // A lasting effect has no place where it began: its pieces start where it is now.
                var drawn = VisualEffectField.Add(
                    into,
                    playing.Effect,
                    playing.Seed,
                    playing.AgeMs,
                    playing.Key is null ? playing.Origin : playing.Now,
                    playing.Now,
                    pixel,
                    assets,
                    reduced ? Math.Min(left, fewer) : left,
                    reduced ? 3 : 1,
                    ReduceFlashing,
                    playing.From,
                    playing.Key is null ? null : new VisualRepeat(playing.StopMs, playing.DriftX, playing.DriftY)
                );
                left -= drawn;
                fewer -= reduced ? drawn : 0;
            }
        }
    }

    /// <summary>Appends the lights of the effects. They fade in and out and merge into one glow.</summary>
    /// <param name="into">The lights of the frame.</param>
    public void AddLights(ICollection<LightSource> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        foreach (var glow in _glows)
        {
            var strength = glow.Strength;
            if (strength <= 0)
            {
                continue;
            }

            var effect = glow.Effect;
            var color = effect.LightColor;
            into.Add(
                new LightSource(
                    glow.At.X,
                    glow.At.Y,
                    effect.LightRadius * WorldUnits.PerTile,
                    new Rgba(color.R, color.G, color.B, color.A),
                    effect.LightFlickers && !ReduceFlashing
                )
                {
                    Strength = strength,
                    Blends = true,
                }
            );
        }
    }

    private void AdvanceGlows(double seconds, VisualLocator locate)
    {
        for (var index = _glows.Count - 1; index >= 0; index--)
        {
            var glow = _glows[index];
            glow.AgeMs += Math.Max(0, seconds) * 1000;
            if (glow.AgeMs >= glow.EndMs)
            {
                _glows.RemoveAt(index);
                continue;
            }

            if (glow.Subject != EntityKey.Empty && locate(glow.Subject) is { } now)
            {
                glow.At = now.Center;
            }
        }
    }

    /// <summary>The flash over the screen now, or <see langword="null"/> for none.</summary>
    public Rgba? Flash()
    {
        Rgba? brightest = null;
        foreach (var playing in _playing)
        {
            var effect = playing.Effect;
            if (
                playing.Key is not null
                || effect.FlashOpacity <= 0
                || playing.AgeMs >= effect.FlashMs
                || !IsViewers(playing)
            )
            {
                continue;
            }

            double opacity;
            if (ReduceFlashing)
            {
                opacity = Math.Min(effect.FlashOpacity, 8) / 100.0;
            }
            else
            {
                // Asked once, when it would first be seen.
                playing.MayFlash ??= Gate.TryFlash();
                if (playing.MayFlash != true)
                {
                    continue;
                }

                opacity =
                    Math.Min(effect.FlashOpacity, VisualEffectDefinition.MaxFlashOpacity)
                    / 100.0
                    * (1 - (playing.AgeMs / effect.FlashMs));
            }

            var alpha = (byte)Math.Round(opacity * 255);
            if (alpha > (brightest?.A ?? 0))
            {
                brightest = new Rgba(effect.FlashColor.R, effect.FlashColor.G, effect.FlashColor.B, alpha);
            }
        }

        return brightest;
    }

    /// <summary>How far the camera is pushed now, in world units; whole art pixels.</summary>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    public (int X, int Y) Shake(int pixel)
    {
        if (!Shakes)
        {
            return default;
        }

        var strength = 0;
        uint step = 0;
        foreach (var playing in _playing)
        {
            var effect = playing.Effect;
            if (
                playing.Key is not null
                || effect.ShakePixels <= 0
                || playing.AgeMs >= effect.ShakeMs
                || !IsViewers(playing)
            )
            {
                continue;
            }

            var now = (int)
                Math.Ceiling(
                    Math.Min(effect.ShakePixels, VisualEffectDefinition.MaxShakePixels)
                        * (1 - (playing.AgeMs / effect.ShakeMs))
                );
            if (now > strength)
            {
                strength = now;
                // A new push thirty times a second, however fast the screen draws.
                step = playing.Seed + (uint)(playing.AgeMs / 33);
            }
        }

        if (strength == 0)
        {
            return default;
        }

        var span = (uint)((strength * 2) + 1);
        return (
            ((int)(ArtMath.Scramble(step) % span) - strength) * pixel,
            ((int)(ArtMath.Scramble(step + 7919) % span) - strength) * pixel
        );
    }

    private const int Priorities = (int)VisualEffectPriority.High + 1;

    private const int MaxRank = (2 * Priorities) - 1;

    private int Rank(Playing playing) => (IsViewers(playing) ? Priorities : 0) + (int)playing.Effect.Priority;

    // What the viewer did to someone else is the viewer's too.
    private bool IsViewers(Playing playing) =>
        Viewer != EntityKey.Empty && (playing.Subject == Viewer || playing.Source == Viewer);

    private sealed class Glow(VisualEffectDefinition effect, EntityKey subject, WorldPosition at)
    {
        private double _holdMs = Math.Max(effect.LightMs, 2 * LightRiseMs);
        private bool _lasting;

        public VisualHoldKey? Key
        {
            get;
            init
            {
                field = value;
                if (value is not null)
                {
                    _lasting = true;
                    _holdMs = double.PositiveInfinity;
                }
            }
        }

        // A lasting light goes out once, but never before it has fully come on.
        public void Release()
        {
            if (_lasting)
            {
                _lasting = false;
                _holdMs = Math.Max(AgeMs, 2 * LightRiseMs);
            }
        }

        public VisualEffectDefinition Effect { get; } = effect;

        public EntityKey Subject { get; } = subject;

        public WorldPosition At { get; set; } = at;

        public double AgeMs { get; set; }

        public double EndMs => _holdMs + LightFallMs;

        public float Strength =>
            AgeMs <= 0 ? 0
            : AgeMs < LightRiseMs ? (float)(AgeMs / LightRiseMs)
            : AgeMs <= _holdMs ? 1
            : (float)Math.Max(0, 1 - ((AgeMs - _holdMs) / LightFallMs));
    }

    private sealed class Playing(VisualEffectDefinition effect, uint seed, EntityKey subject, VisualAnchors origin)
    {
        public VisualEffectDefinition Effect { get; } = effect;

        public uint Seed { get; } = seed;

        public EntityKey Subject { get; } = subject;

        public VisualAnchors Origin { get; } = origin;

        public VisualAnchors Now { get; set; }

        public double AgeMs { get; set; }

        public bool? MayFlash { get; set; }

        public EntityKey Source { get; init; }

        public bool Left { get; set; }

        public VisualSource? From { get; set; }

        public VisualHoldKey? Key { get; init; }

        public bool Held { get; set; }

        public double StopMs { get; set; } = double.PositiveInfinity;

        public double DriftX { get; set; }

        public double DriftY { get; set; }

        private int? _reach;

        // Both where it started and where its character is now: parts may follow or stay.
        public bool CanReach(in RectF view, int pixel, AssetCatalog? assets)
        {
            // A trail reaches as far back as its place moved while a piece lived.
            var trail =
                (DriftX == 0 && DriftY == 0)
                    ? 0
                    : (int)(Math.Max(Math.Abs(DriftX), Math.Abs(DriftY)) * Effect.DurationMs);
            var reach = ((_reach ??= VisualEffectField.Reach(Effect, assets)) * pixel) + trail;
            return Touches(view, Origin, reach)
                || Touches(view, Now, reach)
                || (From is { } source && Crosses(view, source.Now, Now, reach));
        }

        // The box around a beam.
        private static bool Crosses(in RectF view, in VisualAnchors one, in VisualAnchors other, int reach) =>
            Math.Max(one.Feet.X, other.Feet.X) + reach >= view.X
            && Math.Min(one.Feet.X, other.Feet.X) - reach <= view.X + view.Width
            && Math.Max(one.Feet.Y, other.Feet.Y) + reach >= view.Y
            && Math.Min(one.Head.Y, other.Head.Y) - reach <= view.Y + view.Height;

        private static bool Touches(in RectF view, in VisualAnchors at, int reach) =>
            at.Feet.X + reach >= view.X
            && at.Feet.X - reach <= view.X + view.Width
            && at.Feet.Y + reach >= view.Y
            && at.Head.Y - reach <= view.Y + view.Height;
    }
}
