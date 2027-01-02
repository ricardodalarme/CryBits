using CryBits.Client.Interface;
using CryBits.Core.Ids;
using Gum.Wireframe;

namespace CryBits.Client.Screens;

/// <summary>
/// The menu a right click on another player opens. Its rows come from <see cref="ClientWindow.PlayerActions"/>,
/// so a feature adds one without touching this window.
/// </summary>
/// <param name="context">What every window can see.</param>
public sealed class PlayerMenuWindow(ScreenContext context) : ClientWindow(context)
{
    private const string Element = "PlayerMenu";

    private GumInterface? _ui;

    /// <summary>The player the menu is about, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey Player { get; private set; }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Panel;

    private PlayerNames Names => Context.State<PlayerNames>();

    /// <summary>Opens the menu for a player where the pointer is.</summary>
    /// <param name="player">The player.</param>
    /// <returns><see langword="true"/> when there is such a player to act on.</returns>
    public bool Open(EntityKey player)
    {
        if (player == Context.Player.Key || !Names.IsNearby(player))
        {
            IsOpen = false;
            return false;
        }

        Player = player;
        Names.Remember(player);
        Place();
        IsOpen = true;
        Context.Changed();
        return true;
    }

    /// <inheritdoc />
    public override void Shown(string screen, GumInterface ui) => _ui = ui;

    /// <inheritdoc />
    public override void Reset()
    {
        base.Reset();
        Player = EntityKey.Empty;
    }

    /// <inheritdoc />
    public override void Update()
    {
        if (IsOpen && !Names.IsNearby(Player))
        {
            IsOpen = false;
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.player_menu"] = () => IsOpen;
        bindings.Values["player_menu.title"] = () => IsOpen ? Names.Name(Player) : string.Empty;
        bindings.Lists["player_menu.actions"] = Rows;
    }

    private List<ListEntry> Rows()
    {
        if (!IsOpen)
        {
            return [];
        }

        var player = Player;
        return
        [
            .. Context
                .Windows.SelectMany(window => window.PlayerActions(player))
                .Select(row =>
                    row with
                    {
                        Activate = () =>
                        {
                            IsOpen = false;
                            row.Activate();
                        },
                    }
                ),
        ];
    }

    // The menu opens at the pointer and stays inside the screen.
    private void Place()
    {
        if (_ui?.ElementOrNull(Element) is not { } menu || GumInterface.Pointer is not { } at)
        {
            return;
        }

        menu.X = Math.Clamp(at.X, 0, Math.Max(0, GraphicalUiElement.CanvasWidth - menu.AbsoluteWidth));
        menu.Y = Math.Clamp(at.Y, 0, Math.Max(0, GraphicalUiElement.CanvasHeight - menu.AbsoluteHeight));
    }
}
