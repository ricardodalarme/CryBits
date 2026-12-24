using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Effects;

/// <summary>Finds where a character is now, or <see langword="null"/> when it is gone.</summary>
/// <param name="subject">The character.</param>
public delegate VisualAnchors? VisualLocator(EntityKey subject);

/// <summary>The visual effects that are playing.</summary>
public sealed class VisualStage
{
    /// <summary>The most effects playing at once; the oldest makes room for a new one.</summary>
    public const int Capacity = 128;

    private readonly List<Playing> _playing = [];

    /// <summary>How many effects are playing.</summary>
    public int Count => _playing.Count;

    /// <summary>Starts an effect.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="seed">Gives this play its own scatter.</param>
    /// <param name="subject">The character it is on, or <see cref="EntityKey.Empty"/> for a place.</param>
    /// <param name="at">Where it starts.</param>
    public void Start(VisualEffectDefinition effect, uint seed, EntityKey subject, in VisualAnchors at)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (effect.DurationMs <= 0)
        {
            return;
        }

        if (_playing.Count >= Capacity)
        {
            _playing.RemoveAt(0);
        }

        _playing.Add(new Playing(effect, seed, subject, at) { Now = at });
    }

    /// <summary>Stops every effect.</summary>
    public void Clear() => _playing.Clear();

    /// <summary>Moves the effects on in time and drops the finished ones.</summary>
    /// <param name="seconds">Time since the last call.</param>
    /// <param name="locate">Where a character is now.</param>
    public void Advance(double seconds, VisualLocator locate)
    {
        ArgumentNullException.ThrowIfNull(locate);
        for (var index = _playing.Count - 1; index >= 0; index--)
        {
            var playing = _playing[index];
            playing.AgeMs += Math.Max(0, seconds) * 1000;
            if (playing.AgeMs >= playing.Effect.DurationMs)
            {
                _playing.RemoveAt(index);
                continue;
            }

            if (playing.Subject != EntityKey.Empty && locate(playing.Subject) is { } now)
            {
                playing.Now = now;
            }
        }
    }

    /// <summary>Appends every playing effect.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    /// <param name="assets">Gives the size of each picture.</param>
    public void Draw(DrawListBuilder into, int pixel, AssetCatalog? assets = null)
    {
        foreach (var playing in _playing)
        {
            VisualEffectField.Add(into, playing.Effect, playing.Seed, playing.AgeMs, playing.Origin, playing.Now, pixel, assets);
        }
    }

    private sealed class Playing(VisualEffectDefinition effect, uint seed, EntityKey subject, VisualAnchors origin)
    {
        public VisualEffectDefinition Effect { get; } = effect;

        public uint Seed { get; } = seed;

        public EntityKey Subject { get; } = subject;

        public VisualAnchors Origin { get; } = origin;

        public VisualAnchors Now { get; set; }

        public double AgeMs { get; set; }
    }
}
