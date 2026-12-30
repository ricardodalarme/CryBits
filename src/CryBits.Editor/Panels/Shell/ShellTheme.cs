using CryBits.Editor.Workspace;
using Nox.Avalonia;

namespace CryBits.Editor.Panels.Shell;

/// <summary>The choice between the dark and light theme.</summary>
public sealed class ShellTheme : ViewModelBase
{
    private readonly string? _file;

    internal ShellTheme(EditorShellOptions options)
    {
        _file = options.PreferencesFile;
        IsLight = EditorPreferences.Load(_file).LightTheme;
    }

    /// <summary>Whether the light theme is shown. Setting it repaints the editor and remembers the choice.</summary>
    public bool IsLight
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                NoxThemeManager.Instance.SetTheme(value ? NoxThemeMode.Light : NoxThemeMode.Dark);
                (EditorPreferences.Load(_file) with { LightTheme = value }).Save(_file);
            }
        }
    }
}
