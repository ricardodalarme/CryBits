using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// One kind of weather a maker puts on maps: falling particles, darker sky, drifting fog, lightning and
/// sound. Rain, snow, a sandstorm and falling leaves are the same thing with other values.
/// </summary>
[Definition("weather", List = "weathers", Title = "Weather")]
public sealed record WeatherDefinition : Definition<WeatherDefinition>
{
    /// <summary>The most particles one weather puts on a screen.</summary>
    public const int MaxParticles = 1000;

    /// <summary>The picture of one particle, or <see langword="null"/> for a flat drop of <see cref="Color"/>.</summary>
    [Description("The picture of one drop, flake or leaf. Leave it empty for a flat drop of the chosen colour.")]
    [Form(Asset = AssetFamily.Image)]
    public AssetId? Picture { get; init; }

    /// <summary>The colour of a flat particle, and the tint of a picture.</summary>
    [Description("The colour of the drops; alpha makes them see-through.")]
    public LookTint Color { get; init; } = LookTint.White;

    /// <summary>How many particles are on a screen.</summary>
    [Description("How many drops or flakes are on screen at once. Zero for none.")]
    [Range(0, MaxParticles)]
    public int Particles { get; init; }

    /// <summary>The width of a flat particle in art pixels.</summary>
    [Description("How wide one drop is, in art pixels.")]
    [Range(1, 16)]
    [Form(Unit = FormUnit.Pixels)]
    public int Width { get; init; } = 1;

    /// <summary>The height of a flat particle in art pixels.</summary>
    [Description("How long one drop is, in art pixels.")]
    [Range(1, 32)]
    [Form(Unit = FormUnit.Pixels)]
    public int Length { get; init; } = 1;

    /// <summary>The fall speed in art pixels per second; negative rises.</summary>
    [DisplayName("Fall speed")]
    [Description("Art pixels per second downwards. Negative values rise.")]
    [Range(-1000, 1000)]
    [Form(Unit = FormUnit.PixelsPerSecond)]
    public int FallSpeed { get; init; }

    /// <summary>The sideways speed in art pixels per second.</summary>
    [Description("Art pixels per second to the right. Negative values blow to the left.")]
    [Range(-1000, 1000)]
    public int Wind { get; init; }

    /// <summary>How far a particle swings from side to side, in art pixels.</summary>
    [Description("How far a flake swings from side to side while it falls, in art pixels.")]
    [Range(0, 64)]
    public int Sway { get; init; }

    /// <summary>Whether drops splash on the ground.</summary>
    [Description("Whether drops splash where they hit the ground.")]
    public bool Splashes { get; init; }

    /// <summary>How much darker the sky is, in percent.</summary>
    [Description("How much darker this weather makes the map, from 0 to 100.")]
    [Range(0, 100)]
    public int Darkness { get; init; }

    /// <summary>A picture that drifts over the map.</summary>
    [DisplayName("Fog picture")]
    [Description("A picture that drifts over the whole map while this weather lasts.")]
    [Form(Asset = AssetFamily.Image)]
    public AssetId? FogPicture { get; init; }

    /// <summary>How much the fog hides, in percent.</summary>
    [DisplayName("Fog thickness")]
    [Description("How much the fog picture hides, from 0 to 100.")]
    [Range(0, 100)]
    public int FogOpacity { get; init; }

    /// <summary>Lightning flashes per minute.</summary>
    [DisplayName("Lightning per minute")]
    [Description("How often lightning flashes. Zero for none.")]
    [Range(0, 30)]
    public int LightningPerMinute { get; init; }

    /// <summary>The sound that loops while this weather lasts.</summary>
    [Description("A sound that repeats while this weather lasts, such as rain.")]
    [Form(Asset = AssetFamily.Audio)]
    public AssetId? Sound { get; init; }

    /// <summary>The sound after a lightning flash.</summary>
    [Description("The sound that follows each lightning flash.")]
    [Form(Asset = AssetFamily.Audio)]
    public AssetId? Thunder { get; init; }
}
