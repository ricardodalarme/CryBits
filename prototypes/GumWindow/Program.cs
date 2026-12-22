// Usage: [--scale 1.5] [--frames 1200] [--shot file.png] [--text "typed into chat"] [--font cjk.ttf]
using System.Globalization;

var options = new Options();
for (int i = 0; i + 1 < args.Length; i += 2)
{
    string value = args[i + 1];
    options = args[i] switch
    {
        "--scale" => options with { Scale = float.Parse(value, CultureInfo.InvariantCulture) },
        "--frames" => options with { Frames = int.Parse(value, CultureInfo.InvariantCulture) },
        "--shot" => options with { Shot = value },
        "--font" => options with { Font = value },
        "--text" => options with { Text = value },
        _ => throw new ArgumentException($"Unknown option {args[i]}"),
    };
}

using var game = new PrototypeGame(options);
game.Run();

internal sealed record Options
{
    public float Scale { get; init; } = 1;
    public int Frames { get; init; } = 1200;
    public string? Shot { get; init; }
    public string? Font { get; init; }
    public string Text { get; init; } = "Olá, ação!";
}
