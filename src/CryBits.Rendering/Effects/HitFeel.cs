using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Effects;

/// <summary>
/// What makes a hit feel like one: the two characters stop for an instant, the one hit is knocked back a
/// little and flashes. All of it is picture only; nobody moves in the game.
/// </summary>
public sealed class HitFeel
{
    private const double PushMs = 140;

    private readonly Dictionary<EntityKey, double> _stops = [];
    private readonly Dictionary<EntityKey, (double Left, int X, int Y)> _pushes = [];
    private readonly Dictionary<EntityKey, (double Left, double Whole)> _flashes = [];

    /// <summary>Whether characters do not flash.</summary>
    public bool ReduceFlashing { get; set; }

    /// <summary>The characters that are stopped now.</summary>
    public IEnumerable<EntityKey> Stopped => _stops.Keys;

    /// <summary>Feels a hit of an effect.</summary>
    /// <param name="effect">The effect that hit.</param>
    /// <param name="victim">Who was hit.</param>
    /// <param name="victimAt">Where they are.</param>
    /// <param name="attacker">Who hit them.</param>
    /// <param name="attackerAt">Where the attacker is.</param>
    /// <param name="pixel">The side of one art pixel in world units.</param>
    public void Strike(
        VisualEffectDefinition effect,
        EntityKey victim,
        WorldPosition victimAt,
        EntityKey attacker,
        WorldPosition attackerAt,
        int pixel
    )
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (effect.HitStopMs > 0)
        {
            var stop = Math.Min(effect.HitStopMs, VisualEffectDefinition.MaxHitStopMs);
            _stops[victim] = stop;
            _stops[attacker] = stop;
        }

        if (effect.PushPixels > 0)
        {
            double x = victimAt.X - attackerAt.X;
            double y = victimAt.Y - attackerAt.Y;
            var length = Math.Sqrt((x * x) + (y * y));
            var far = Math.Min(effect.PushPixels, VisualEffectDefinition.MaxPushPixels) * pixel;
            if (length > 0)
            {
                _pushes[victim] = (PushMs, (int)(x * far / length), (int)(y * far / length));
            }
        }

        Flash(effect, victim);
    }

    /// <summary>Flashes a character for an effect, if the effect asks for it.</summary>
    /// <param name="effect">The effect that happened to them.</param>
    /// <param name="key">The character.</param>
    public void Flash(VisualEffectDefinition effect, EntityKey key)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (effect.VictimFlashMs > 0)
        {
            var flash = Math.Min(effect.VictimFlashMs, VisualEffectDefinition.MaxVictimFlashMs);
            _flashes[key] = (flash, flash);
        }
    }

    /// <summary>Moves time on.</summary>
    /// <param name="seconds">Time since the last call.</param>
    public void Advance(double seconds)
    {
        var ms = Math.Max(0, seconds) * 1000;
        foreach (var (key, left) in _stops)
        {
            if (left <= ms)
            {
                _stops.Remove(key);
            }
            else
            {
                _stops[key] = left - ms;
            }
        }

        foreach (var (key, push) in _pushes)
        {
            if (push.Left <= ms)
            {
                _pushes.Remove(key);
            }
            else
            {
                _pushes[key] = push with { Left = push.Left - ms };
            }
        }

        foreach (var (key, flash) in _flashes)
        {
            if (flash.Left <= ms)
            {
                _flashes.Remove(key);
            }
            else
            {
                _flashes[key] = flash with { Left = flash.Left - ms };
            }
        }
    }

    /// <summary>How far a character is drawn from where it is, in world units.</summary>
    /// <param name="key">The character.</param>
    public (int X, int Y) Push(EntityKey key)
    {
        if (!_pushes.TryGetValue(key, out var push))
        {
            return default;
        }

        var share = push.Left / PushMs;
        return ((int)(push.X * share), (int)(push.Y * share));
    }

    /// <summary>How strongly a character flashes now.</summary>
    /// <param name="key">The character.</param>
    public byte FlashOf(EntityKey key) =>
        !ReduceFlashing && _flashes.TryGetValue(key, out var flash) ? (byte)(255 * flash.Left / flash.Whole) : (byte)0;

    /// <summary>Forgets every hit.</summary>
    public void Clear()
    {
        _stops.Clear();
        _pushes.Clear();
        _flashes.Clear();
    }
}
