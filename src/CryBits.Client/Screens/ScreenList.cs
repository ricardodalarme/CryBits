using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Character;
using CryBits.Client.Screens.CombatLog;
using CryBits.Client.Screens.Dialogue;
using CryBits.Client.Screens.Equipment;
using CryBits.Client.Screens.Hotbar;
using CryBits.Client.Screens.Hud;
using CryBits.Client.Screens.Inventory;
using CryBits.Client.Screens.KeyBindings;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Screens.Party;
using CryBits.Client.Screens.Quests;
using CryBits.Client.Screens.Settings;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Screens.Shop;
using CryBits.Client.Screens.Statuses;
using CryBits.Client.Screens.Target;
using CryBits.Client.Screens.Trade;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Commands;
using CryBits.Rendering.Views;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Screens;

/// <summary>
/// The windows of one client. It feeds them frames and events and puts their names together for the
/// screen files; it has no drawing in it, so it can be tested without a window.
/// </summary>
public sealed class ScreenList
{
    private readonly ScreenContext _context;
    private readonly List<ScreenPart> _parts = [];
    private readonly InterfaceBindings _bindings = new();
    private readonly ClientEventReader _events;
    private readonly HudWatch _hud;
    private readonly LiveClientSession _session;

    /// <summary>Creates the windows.</summary>
    /// <param name="session">The session the actions use.</param>
    /// <param name="runtime">The runtime whose events fill the chat log.</param>
    /// <param name="world">The replicated world.</param>
    /// <param name="player">Who plays.</param>
    /// <param name="content">The game's content.</param>
    /// <param name="options">The user options file store, or <see langword="null"/> for in-memory defaults.</param>
    public ScreenList(
        LiveClientSession session,
        ClientRuntime runtime,
        ReplicaWorld world,
        ClientUiLocalPlayer player,
        Func<ContentSnapshot> content,
        ClientOptionsStore? options = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _session = session;
        _events = runtime.Events.Subscribe();
        _context = new ScreenContext(session, world, player, content, options, _bindings, _parts.Add);
        _hud = new HudWatch(_context, PlayerTarget.Of(_context));
        CombatState.Of(_context);
        _parts.Add(new MenusWindow(_context));
        _parts.Add(new CombatLogWindow(_context));
        _parts.Add(new StatusesWindow(_context));
        _parts.Add(new TargetWindow(_context));
        _parts.Add(new SettingsWindow(_context));
        _parts.Add(new DialogueWindow(_context));
        _parts.Add(new KeyBindingsWindow(_context));
        _parts.Add(new HudWindow(_context));
        _parts.Add(new QuestsWindow(_context));
        _parts.Add(new PartyWindow(_context));
        _parts.Add(new TradeWindow(_context));
        _parts.Add(new InventoryWindow(_context));
        _parts.Add(new EquipmentWindow(_context));
        _parts.Add(new CharacterWindow(_context));
        _parts.Add(new ShopWindow(_context));
        _parts.Add(new HotbarWindow(_context));
        Bind(_bindings);
    }

    /// <summary>What every window can see.</summary>
    public ScreenContext Context => _context;

    /// <summary>The names screen files can use.</summary>
    public InterfaceBindings Bindings => _bindings;

    /// <summary>The player's options.</summary>
    public ClientPreferences Preferences => _context.Options;

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Player => _context.Self;

    /// <summary>One window, or one of the small classes windows share.</summary>
    /// <typeparam name="T">Its class.</typeparam>
    public T Get<T>()
        where T : ScreenPart => _parts.OfType<T>().Single();

    /// <summary>Tells every window that a screen file was put on display.</summary>
    /// <param name="screen">The screen's name.</param>
    /// <param name="ui">The interface showing it.</param>
    public void Shown(string screen, GumInterface ui)
    {
        foreach (ClientWindow window in _parts.OfType<ClientWindow>())
        {
            window.Shown(screen, ui);
        }
    }

    /// <summary>Applies completed requests on this thread and collects what happened since the last frame.</summary>
    public void Update()
    {
        long snapshots = _session.SnapshotCount;
        var eventsRead = false;
        _context.Requests.Apply();
        foreach (ScreenPart part in _parts)
        {
            part.BeginFrame();
        }

        while (_events.TryRead(out ClientEvent raised))
        {
            eventsRead = true;
            if (raised.Kind == ClientEventKind.CommandRejected)
            {
                Refused((CommandRejectionReason)raised.Detail);
                continue;
            }

            foreach (ScreenPart part in _parts)
            {
                part.OnEvent(raised);
            }
        }

        foreach (ScreenPart part in _parts)
        {
            part.Update();
        }

        bool noticeExpired = _context.Log.Expire();
        bool snapshotChanged = _hud.Changed(snapshots, ShowsNearbyPlayers());
        if (eventsRead || snapshotChanged || noticeExpired)
        {
            _context.Changed();
        }
    }

    /// <summary>Gives the windows a frame's keys while playing, and opens and closes them.</summary>
    /// <param name="keys">This frame's keys.</param>
    public KeyReach ReadKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ClientWindow[] windows = [.. _parts.OfType<ClientWindow>()];
        foreach (ClientWindow window in windows)
        {
            if (window.ReadCapturedKeys(keys))
            {
                return KeyReach.Captured;
            }
        }

        foreach (ClientWindow window in windows)
        {
            if (window.ToggleAction != InputAction.None && keys.WasPressed(window.ToggleAction))
            {
                window.IsOpen = !window.IsOpen;
            }
        }

        bool itemWindows = windows.Any(static window => window is { IsOpen: true, Kind: WindowKind.Items });
        bool modal = itemWindows || windows.Any(static window => window is { IsOpen: true, Kind: WindowKind.Modal });
        if (itemWindows)
        {
            GridKeys.Read(keys, ItemGrids.Of(_context));
            foreach (ClientWindow window in windows)
            {
                window.ReadItemKeys(keys);
            }
        }
        else
        {
            foreach (ClientWindow window in windows.Where(static window => window.IsOpen))
            {
                window.ReadOpenKeys(keys);
            }
        }

        // Escape first drops a picked up item, then closes the windows.
        if (keys.WasPressed(InputAction.Menu) && !keys.Ui.CancelGrid())
        {
            CloseAll();
        }

        if (modal && keys.PadPressed(Buttons.B) && !keys.Ui.CancelGrid())
        {
            CloseAll();
        }

        if (modal)
        {
            return KeyReach.Modal;
        }

        foreach (ClientWindow window in windows)
        {
            window.ReadWorldKeys(keys);
        }

        return KeyReach.Free;
    }

    /// <summary>Gives the windows the keys that work whenever no text box has the keyboard.</summary>
    /// <param name="keys">This frame's keys.</param>
    public void ReadAlwaysKeys(ScreenKeys keys)
    {
        foreach (ClientWindow window in _parts.OfType<ClientWindow>())
        {
            window.ReadAlwaysKeys(keys);
        }
    }

    /// <summary>Closes every window that can be closed, as Escape does.</summary>
    public void CloseAll()
    {
        foreach (ClientWindow window in _parts.OfType<ClientWindow>())
        {
            if (window.Kind != WindowKind.Fixed)
            {
                window.Close();
            }
        }
    }

    // A reason the player knows is always told; an unknown one only when a window was waiting for an answer.
    private void Refused(CommandRejectionReason reason)
    {
        string? why = Refusals.Text(_context.Texts, reason);
        string told = why ?? _context.Texts.Local("ui.refusal.default", "The server refused that.");
        var waiting = false;
        foreach (ScreenPart part in _parts)
        {
            waiting |= part.OnRefused(told);
        }

        if (waiting || why is not null)
        {
            _context.Log.Add(told);
        }
    }

    private bool ShowsNearbyPlayers()
    {
        foreach (ScreenPart part in _parts)
        {
            if (part is ClientWindow { IsOpen: true, ShowsNearbyPlayers: true })
            {
                return true;
            }
        }

        return false;
    }

    private void Bind(InterfaceBindings bindings)
    {
        foreach (ScreenPart part in _parts)
        {
            var own = new InterfaceBindings();
            part.Bind(own);
            bindings.Add(own);
        }

        bindings.DynamicValues = name => First(part => part.DynamicValue(name));
        bindings.DynamicPercents = name => First(part => part.DynamicPercent(name));
        bindings.DynamicFlags = name => First(part => part.DynamicFlag(name));
        bindings.DynamicActions = name => First(part => part.DynamicAction(name));
    }

    private T? First<T>(Func<ScreenPart, T?> resolve)
        where T : class
    {
        foreach (ScreenPart part in _parts)
        {
            if (resolve(part) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
