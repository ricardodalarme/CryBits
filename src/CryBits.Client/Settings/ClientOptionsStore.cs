using CryBits.Client.Game;
using CryBits.Client.Input;
using System.Globalization;
using System.Text;

namespace CryBits.Client.Settings;

/// <summary>
/// Reads and writes the player's options file.
/// </summary>
/// <remarks>
/// The file is small, line based text so a player or support person can read it. The
/// <c>[bindings]</c> section is exactly the format <see cref="InputActionMap.ToText"/> emits, so a
/// binding file can be pasted between games. The <c>[windows]</c> section has one
/// <c>window|player|widthxheight|x,y</c> line per placement. A missing or malformed line falls back
/// to the default for that field instead of preventing the client from starting.
/// </remarks>
public sealed class ClientOptionsStore
{
    private const string BindingsSection = "[bindings]";
    private const string WindowsSection = "[windows]";

    /// <summary>Creates a store over one file path.</summary>
    /// <param name="path">The options file path.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    public ClientOptionsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
    }

    /// <summary>The options file path.</summary>
    public string Path { get; }

    /// <summary>Returns the per-user default options path.</summary>
    /// <returns>The path of the client options file.</returns>
    public static string DefaultPath()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root))
        {
            root = AppContext.BaseDirectory;
        }

        return System.IO.Path.Combine(root, "CryBits", "client-options.txt");
    }

    /// <summary>Loads the options, or returns <see cref="ClientOptions.Default"/> when no file exists.</summary>
    /// <returns>The normalized options.</returns>
    public ClientOptions Load()
    {
        if (!File.Exists(Path))
        {
            return ClientOptions.Default;
        }

        try
        {
            return Parse(File.ReadAllText(Path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ClientOptions.Default;
        }
    }

    /// <summary>Saves the options, creating the parent folder when needed.</summary>
    /// <param name="options">The options to write.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public void Save(ClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string? folder = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        string temporary = Path + ".tmp";
        File.WriteAllText(temporary, ToText(options));
        File.Move(temporary, Path, overwrite: true);
    }

    /// <summary>Formats options as options-file text.</summary>
    /// <param name="options">The options to format.</param>
    /// <returns>The text that <see cref="Parse"/> reads back.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static string ToText(ClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ClientOptions normalized = options.Normalized();
        var text = new StringBuilder();
        text.AppendLine("# CryBits client options. Edit or delete this file to reset.");
        text.Append("volume = ").AppendLine(normalized.MasterVolume.ToString("R", CultureInfo.InvariantCulture));
        text.Append("music = ").AppendLine(normalized.MusicVolume.ToString("R", CultureInfo.InvariantCulture));
        text.Append("sound = ").AppendLine(normalized.SoundVolume.ToString("R", CultureInfo.InvariantCulture));
        text.Append("mute = ").AppendLine(normalized.Mute ? "true" : "false");
        text.Append("ambient = ").AppendLine(normalized.AmbientVolume.ToString("R", CultureInfo.InvariantCulture));
        text.Append("reduce_flashing = ").AppendLine(normalized.ReduceFlashing ? "true" : "false");
        text.Append("less_weather = ").AppendLine(normalized.LessWeather ? "true" : "false");
        text.Append("unfiltered_chat = ").AppendLine(normalized.UnfilteredChat ? "true" : "false");
        text.Append("less_effects = ").AppendLine(normalized.LessEffects ? "true" : "false");
        text.Append("no_screen_shake = ").AppendLine(normalized.NoScreenShake ? "true" : "false");
        text.Append("hide_small_numbers = ").AppendLine(normalized.HideSmallNumbers ? "true" : "false");
        text.Append("interface_scale = ").AppendLine(
            normalized.InterfaceScale.ToString(CultureInfo.InvariantCulture));
        text.Append("minimap_zoom = ").AppendLine(
            normalized.MinimapZoom.ToString(CultureInfo.InvariantCulture));
        text.Append("minimap_round = ").AppendLine(normalized.MinimapRound ? "true" : "false");
        text.AppendLine();
        text.AppendLine(BindingsSection);
        text.Append(normalized.Bindings.ToText());
        text.AppendLine();
        text.AppendLine(WindowsSection);
        foreach (WindowLayoutEntry entry in normalized.Windows.Entries())
        {
            text.AppendLine(WindowLayoutText.Format(entry));
        }

        return text.ToString();
    }

    /// <summary>Parses options-file text, falling back per field when a line is malformed.</summary>
    /// <param name="text">The text to parse.</param>
    /// <returns>The normalized options.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static ClientOptions Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        float master = ClientOptions.DefaultMasterVolume;
        float music = ClientOptions.DefaultMusicVolume;
        float sound = ClientOptions.DefaultSoundVolume;
        bool mute = false;
        float ambient = ClientOptions.DefaultAmbientVolume;
        bool reduceFlashing = false;
        bool lessWeather = false;
        bool lessEffects = false;
        bool unfiltered = false;
        bool noScreenShake = false;
        bool hideSmallNumbers = false;
        int interfaceScale = Display.MinimumInterfaceScale;
        int minimapZoom = ClientOptions.DefaultMinimapZoom;
        bool minimapRound = false;
        var bindingLines = new List<string>();
        WindowLayout windows = WindowLayout.Empty;
        var section = string.Empty;

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line.ToLowerInvariant();
                continue;
            }

            if (section == "[bindings]")
            {
                bindingLines.Add(line);
                continue;
            }

            if (section == "[windows]")
            {
                if (WindowLayoutText.TryParse(line, out WindowLayoutEntry entry))
                {
                    windows = windows.With(
                        entry.Key.Window,
                        entry.Key.Player,
                        entry.Key.Width,
                        entry.Key.Height,
                        entry.Position);
                }

                continue;
            }

            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            string name = line[..separator].Trim().ToLowerInvariant();
            string value = line[(separator + 1)..].Trim();
            switch (name)
            {
                case "volume":
                    master = ParseVolume(value, master);
                    break;
                case "music":
                    music = ParseVolume(value, music);
                    break;
                case "sound":
                    sound = ParseVolume(value, sound);
                    break;
                case "ambient":
                    ambient = float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedAmbient)
                        ? parsedAmbient
                        : ambient;
                    break;
                case "reduce_flashing":
                    reduceFlashing = bool.TryParse(value, out bool parsedFlashing) ? parsedFlashing : reduceFlashing;
                    break;
                case "less_weather":
                    lessWeather = bool.TryParse(value, out bool parsedLess) ? parsedLess : lessWeather;
                    break;
                case "unfiltered_chat":
                    unfiltered = bool.TryParse(value, out bool parsedUnfiltered) ? parsedUnfiltered : unfiltered;
                    break;
                case "less_effects":
                    lessEffects = bool.TryParse(value, out bool parsedEffects) ? parsedEffects : lessEffects;
                    break;
                case "no_screen_shake":
                    noScreenShake = bool.TryParse(value, out bool parsedShake) ? parsedShake : noScreenShake;
                    break;
                case "hide_small_numbers":
                    hideSmallNumbers = bool.TryParse(value, out bool parsedSmall) ? parsedSmall : hideSmallNumbers;
                    break;
                case "mute":
                    mute = bool.TryParse(value, out bool parsedMute) ? parsedMute : mute;
                    break;
                case "interface_scale":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int scale))
                    {
                        interfaceScale = Math.Clamp(scale, Display.MinimumInterfaceScale, Display.MaximumInterfaceScale);
                    }

                    break;
                case "minimap_zoom":
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int zoom))
                    {
                        minimapZoom = Math.Clamp(zoom, ClientOptions.MinimumMinimapZoom, ClientOptions.MaximumMinimapZoom);
                    }

                    break;
                case "minimap_round":
                    minimapRound = bool.TryParse(value, out bool parsedRound) ? parsedRound : minimapRound;
                    break;
            }
        }

        InputActionMap bindings = InputActionMap.Default;
        if (bindingLines.Count > 0
            && InputActionMap.TryParse(string.Join('\n', bindingLines), out InputActionMap? parsed, out _))
        {
            bindings = parsed.WithNewDefaults();
        }

        return new ClientOptions
        {
            MasterVolume = master,
            MusicVolume = music,
            SoundVolume = sound,
            Mute = mute,
            AmbientVolume = ambient,
            ReduceFlashing = reduceFlashing,
            LessWeather = lessWeather,
            LessEffects = lessEffects,
            UnfilteredChat = unfiltered,
            NoScreenShake = noScreenShake,
            HideSmallNumbers = hideSmallNumbers,
            InterfaceScale = interfaceScale,
            MinimapZoom = minimapZoom,
            MinimapRound = minimapRound,
            Bindings = bindings,
            Windows = windows,
        }.Normalized();
    }

    private static float ParseVolume(string value, float fallback) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && float.IsFinite(parsed)
            ? Math.Clamp(parsed, 0f, 1f)
            : fallback;
}
