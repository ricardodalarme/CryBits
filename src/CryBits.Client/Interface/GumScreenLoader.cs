using CryBits.Client.Script;
using CryBits.Client.Settings;
using Gum;
using Gum.DataTypes;
using Gum.Forms;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Wireframe;
using Microsoft.Xna.Framework.Graphics;

namespace CryBits.Client.Interface;

/// <summary>Loads the Gum project and screens, and finds the widgets on the screen on display.</summary>
internal sealed class GumScreenLoader
{
    internal static readonly string[] MovableWindows =
    [
        "InventoryWindow",
        "CharacterWindow",
        "ShopWindow",
        "BankWindow",
        "CraftingWindow",
        "QuestLogWindow",
        "HotbarWindow",
        "PartyWindow",
        "TradeWindow",
        "SettingsWindow",
        "KeyBindingsWindow",
        "CombatLogWindow",
        "SpellBookWindow",
        "MapWindow",
    ];

    private readonly Func<(int Width, int Height)>? _windowSize;
    private readonly Func<string, int, int, WindowPosition?>? _savedWindowPosition;
    private readonly Func<Portrait, Texture2D?>? _portraits;
    private readonly Action<string, int, int, float, float>? _windowMoved;

    public GumScreenLoader(
        Microsoft.Xna.Framework.Game game,
        InterfaceFiles files,
        ScriptPlayer? script,
        Func<(int Width, int Height)>? windowSize,
        Func<string, int, int, WindowPosition?>? savedWindowPosition,
        Action<string, int, int, float, float>? windowMoved,
        Func<Portrait, Texture2D?>? portraits
    )
    {
        ArgumentNullException.ThrowIfNull(files);

        _windowSize = windowSize;
        _savedWindowPosition = savedWindowPosition;
        _windowMoved = windowMoved;
        _portraits = portraits;
        ProjectPath = files.ProjectPath;
        files.Mount();
        Project = GumService.Default.Initialize(game, files.ProjectPath)
            ?? throw new InvalidDataException("The interface project did not load: " + files.ProjectPath);
        if (script is not null)
        {
            FormsUtilities.SetCursor(new ScriptCursor(game.Window, script));
            FormsUtilities.SetKeyboard(new ScriptKeyboard(script));
        }

        GumService.Default.UseKeyboardDefaults();
    }

    internal GumProjectSave Project { get; }

    internal GraphicalUiElement? Root { get; private set; }

    public string ProjectPath { get; }

    public string ScreenName { get; private set; } = string.Empty;

    public bool Has(string name) => Project.Screens.Any(candidate => candidate.Name == name);

    public ScreenSave Open(string name)
    {
        var screen = Project.Screens.FirstOrDefault(candidate => candidate.Name == name)
            ?? throw new InvalidDataException($"The interface has no screen named '{name}'.");
        Root?.RemoveFromRoot();
        Root = screen.ToGraphicalUiElement();
        Root.AddToRoot();
        ScreenName = name;
        return screen;
    }

    public void ApplySavedWindowPositions()
    {
        if (_savedWindowPosition is null || Root is null)
        {
            return;
        }

        var (width, height) = CurrentWindowSize();
        foreach (var name in MovableWindows)
        {
            var element = Root.GetGraphicalUiElementByName(name);
            if (element is not null && _savedWindowPosition(name, width, height) is { } position)
            {
                element.X = position.X;
                element.Y = position.Y;
            }
        }
    }

    public (int Width, int Height) CurrentWindowSize() =>
        _windowSize?.Invoke()
        ?? ((int)MathF.Round(GraphicalUiElement.CanvasWidth), (int)MathF.Round(GraphicalUiElement.CanvasHeight));

    public void NotifyWindowMoved(string name, float x, float y)
    {
        var (width, height) = CurrentWindowSize();
        _windowMoved?.Invoke(name, width, height, x, y);
    }

    public Texture2D? Picture(Portrait portrait) => _portraits?.Invoke(portrait);

    public void RefreshLayout() => Root?.UpdateLayout();

    public TextBox TextBox(string name) => Control<TextBox>(name);

    public PasswordBox PasswordBox(string name) => Control<PasswordBox>(name);

    public GraphicalUiElement? ElementOrNull(string name) => Root?.GetGraphicalUiElementByName(name);

    public GraphicalUiElement? Find(string name, int? index = null)
    {
        var element = Root?.GetGraphicalUiElementByName(name);
        if (element is not null && index is { } row)
        {
            element = row >= 0 && row < element.Children.Count ? element.Children[row] : null;
        }

        for (var at = element; at is not null; at = at.Parent)
        {
            if (!at.Visible)
            {
                return null;
            }
        }

        return element;
    }

    public GraphicalUiElement Element(string name) =>
        Root?.GetGraphicalUiElementByName(name)
        ?? throw new InvalidDataException($"Screen '{ScreenName}' has no element named '{name}'.");

    public T Control<T>(string name)
        where T : FrameworkElement =>
        Root?.FindFormsControl<T>(name)
        ?? throw new InvalidDataException($"Screen '{ScreenName}' needs a {typeof(T).Name} named '{name}'.");

    public GraphicalUiElement Component(string component) =>
        Project.Components.FirstOrDefault(candidate => candidate.Name == component)?.ToGraphicalUiElement()
        ?? throw new InvalidDataException($"The interface needs the component '{component}'.");

    internal static string TextIn(GraphicalUiElement element) =>
        element is TextRuntime runtime ? runtime.Text ?? string.Empty
        : element is InteractiveGue { FormsControlAsObject: var control }
        && control switch
        {
            Label label => label.Text,
            TextBox box => box.Text,
            Button button => button.Text,
            _ => null,
        }
            is { } text
            ? text
        : string.Join('\n', (element.Children ?? []).OfType<GraphicalUiElement>().Where(c => c.Visible).Select(TextIn));
}
