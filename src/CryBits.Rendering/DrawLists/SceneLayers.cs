using CryBits.Content.Maps;

namespace CryBits.Rendering.DrawLists;

/// <summary>
/// The render layers of a composed scene.
/// </summary>
/// <remarks>
/// Layers are coarse groups that never interleave: a tile is either below the ground entities or above
/// every character. The Y sort inside a layer resolves overlapping sprites, so a character with a
/// larger Y draws in front of one with a smaller Y.
/// </remarks>
public static class SceneLayers
{
    /// <summary>The bottom map ground layer; each ground layer above it takes the next number.</summary>
    public const int Ground = 0;

    /// <summary>Ground area warnings and markers painted over the tiles.</summary>
    public const int GroundWarnings = 50;

    /// <summary>Items and effects lying on the ground.</summary>
    public const int GroundEntities = 100;

    /// <summary>Visual effects lying on the ground.</summary>
    public const int GroundEffects = 150;

    /// <summary>Players and non-player characters.</summary>
    public const int Characters = 200;

    /// <summary>
    /// The bottom map fringe layer, above every character; each fringe layer above it takes the next number.
    /// </summary>
    public const int Fringe = 300;

    /// <summary>Things drawn over the characters and over every fringe layer.</summary>
    public const int AboveMap = Fringe + MapLayer.MaxPerKind;

    /// <summary>Ground area warnings on a raised floor, above the fringe and below the characters.</summary>
    public const int RaisedWarnings = AboveMap + 5;

    /// <summary>Those on a bridge, whose art is painted on the fringe.</summary>
    public const int RaisedCharacters = AboveMap + 10;

    /// <summary>Rain, snow and fog, drawn above the map and dimmed by the dark.</summary>
    public const int Weather = 360;

    /// <summary>The darkness and the glow of lights.</summary>
    public const int Lighting = 380;

    /// <summary>Visual effects that stay bright at night.</summary>
    public const int GlowingEffects = 385;

    /// <summary>Lightning, above the dark.</summary>
    public const int Flash = 390;

    /// <summary>Screen effects, weather, and other overlays.</summary>
    public const int Overlays = 400;

    /// <summary>Debug aids drawn last.</summary>
    public const int Debug = 500;
}
