namespace CryBits.Editor.Panels.Effects;

/// <summary>How the game is made to play the effect.</summary>
public enum EffectPlayAs
{
    /// <summary>One time, as a hit or a cast.</summary>
    Once = 0,

    /// <summary>Over and over while something lasts, as a status or a spell being prepared.</summary>
    Lasting = 1,

    /// <summary>Around a shot that flies to the other character.</summary>
    Shot = 2,
}
