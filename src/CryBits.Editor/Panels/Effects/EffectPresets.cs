using CryBits.Content.Definitions;

namespace CryBits.Editor.Panels.Effects;

/// <summary>A ready-made effect to start from. It needs no picture or sound files.</summary>
/// <param name="Name">What the maker reads, and the name the new effect gets.</param>
/// <param name="Template">Everything but the identity and the name.</param>
public sealed record EffectPreset(string Name, VisualEffectDefinition Template)
{
    /// <summary>The presets, in the order they are offered.</summary>
    public static IReadOnlyList<EffectPreset> All { get; } =
    [
        Of(
            "Fire burst",
            light: 3,
            lightColor: new(255, 150, 60),
            groups:
            [
                Burst(36, 450, 55, new(255, 220, 90), new(200, 40, 0, 0), size: 4, gravity: -30, glow: true),
                Burst(10, 700, 20, new(120, 110, 100, 180), new(60, 60, 60, 0), size: 3, gravity: -40),
            ]
        ),
        Of(
            "Ice burst",
            light: 2,
            lightColor: new(140, 200, 255),
            groups:
            [
                Burst(32, 500, 60, new(230, 250, 255), new(60, 140, 255, 0), size: 3, gravity: 40, glow: true),
                Burst(14, 700, 15, new(180, 230, 255, 200), new(120, 180, 255, 0), size: 2, area: 8),
            ]
        ),
        Of(
            "Heal",
            light: 2,
            lightColor: new(150, 255, 170),
            groups:
            [
                Burst(
                    30,
                    800,
                    22,
                    new(200, 255, 190),
                    new(60, 220, 110, 0),
                    direction: 270,
                    spread: 20,
                    area: 9,
                    emit: 500,
                    follows: true,
                    glow: true,
                    anchor: VisualEffectAnchor.Feet
                ),
            ]
        ),
        Of(
            "Slash",
            groups:
            [
                Burst(
                    18,
                    180,
                    60,
                    new(255, 255, 255),
                    new(170, 200, 255, 0),
                    size: 3,
                    spread: 100,
                    offsetX: 9,
                    follows: true
                ) with
                {
                    Turns = true,
                },
            ]
        ),
        Of(
            "Level up",
            light: 3,
            lightColor: new(255, 220, 120),
            groups:
            [
                Burst(
                    60,
                    900,
                    30,
                    new(255, 240, 150),
                    new(255, 180, 40, 0),
                    size: 3,
                    direction: 270,
                    spread: 20,
                    area: 10,
                    gravity: -20,
                    emit: 600,
                    follows: true,
                    glow: true,
                    anchor: VisualEffectAnchor.Feet
                ),
            ]
        ),
        Of(
            "Dust",
            groups:
            [
                Burst(
                    14,
                    450,
                    22,
                    new(200, 170, 130, 200),
                    new(160, 130, 100, 0),
                    size: 3,
                    direction: 270,
                    spread: 140,
                    area: 5,
                    anchor: VisualEffectAnchor.Feet
                ),
            ]
        ),
        Of(
            "Rain splash",
            groups:
            [
                Burst(
                    10,
                    260,
                    35,
                    new(200, 225, 255, 230),
                    new(120, 170, 255, 0),
                    size: 1,
                    direction: 270,
                    spread: 120,
                    gravity: 220,
                    area: 4,
                    anchor: VisualEffectAnchor.Feet
                ),
            ]
        ),
        Of(
            "Explosion",
            light: 5,
            lightColor: new(255, 190, 90),
            shake: 4,
            groups:
            [
                Burst(90, 500, 110, new(255, 240, 170), new(220, 60, 0, 0), size: 5, glow: true),
                Burst(30, 1100, 30, new(90, 80, 75, 220), new(40, 40, 40, 0), size: 6, gravity: -25, area: 6),
            ]
        ),
        Of(
            "Poison cloud",
            groups:
            [
                Burst(
                    40,
                    1100,
                    10,
                    new(150, 220, 90, 180),
                    new(70, 130, 40, 0),
                    size: 5,
                    area: 11,
                    gravity: -8,
                    emit: 600,
                    follows: true
                ),
            ]
        ),
        Of(
            "Smoke",
            groups:
            [
                Burst(
                    24,
                    1400,
                    14,
                    new(160, 160, 165, 190),
                    new(90, 90, 95, 0),
                    size: 5,
                    direction: 270,
                    spread: 40,
                    gravity: -12,
                    area: 4,
                    emit: 800
                ),
            ]
        ),
    ];

    /// <inheritdoc />
    public override string ToString() => Name;

    private static EffectPreset Of(
        string name,
        VisualEffectParticles[] groups,
        int light = 0,
        LookTint? lightColor = null,
        int shake = 0
    ) =>
        new(
            name,
            new VisualEffectDefinition
            {
                Id = default,
                Name = default,
                Particles = [.. groups],
                LightRadius = light,
                LightColor = lightColor ?? new LookTint(255, 168, 82),
                ShakePixels = shake,
            }
        );

    private static VisualEffectParticles Burst(
        int count,
        int life,
        int speed,
        LookTint from,
        LookTint to,
        int size = 2,
        int direction = 0,
        int spread = 360,
        int area = 2,
        int gravity = 0,
        int emit = 0,
        int offsetX = 0,
        bool follows = false,
        bool glow = false,
        VisualEffectAnchor anchor = VisualEffectAnchor.Center
    ) =>
        new()
        {
            Count = count,
            LifeMs = life,
            Speed = speed,
            ColorStart = from,
            ColorEnd = to,
            SizeStart = size,
            SizeEnd = 1,
            Direction = direction,
            Spread = spread,
            AreaRadius = area,
            Gravity = gravity,
            EmitMs = emit,
            OffsetX = offsetX,
            Follows = follows,
            Additive = glow,
            GlowsInDark = glow,
            Anchor = anchor,
        };
}
