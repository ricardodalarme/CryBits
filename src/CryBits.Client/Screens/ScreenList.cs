using CryBits.Client.Inventory;
using CryBits.Contracts.Common;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Modules;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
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
    private readonly List<ScreenPart> _windowParts = [];

    // The parts of the current game, then the windows: what is fed each frame.
    private ScreenPart[] _parts = [];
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
    /// <param name="modules">The game's client modules, or <see langword="null"/> for the built-in windows alone.</param>
    public ScreenList(
        LiveClientSession session,
        ClientRuntime runtime,
        ReplicaWorld world,
        ClientUiLocalPlayer player,
        Func<ContentSnapshot> content,
        ClientOptionsStore? options = null,
        ClientModel? modules = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _session = session;
        _events = runtime.Events.Subscribe();
        _context = new ScreenContext(session, world, player, content, options, _bindings, Add);
        _context.GameChanged += StartOver;
        _hud = new HudWatch(_context);
        foreach (ModuleWindow window in (modules ?? BuiltInWindows.Alone()).Windows)
        {
            Add(window.Create(_context));
        }

        Gather();
        Bind(_bindings);
        Bind(_bindings, modules);
    }

    /// <summary>What every window can see.</summary>
    public ScreenContext Context => _context;

    /// <summary>The names screen files can use.</summary>
    public InterfaceBindings Bindings => _bindings;

    /// <summary>The player's options.</summary>
    public ClientPreferences Preferences => _context.Options;

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Player => _context.Self;

    /// <summary>Where the player is.</summary>
    public ClientScreen Screen => _context.Screen;

    /// <summary>What is known about the world the player is in. Read it again after entering or leaving.</summary>
    public GameSession Game => _context.Game;

    /// <summary>One window, or one of the small classes windows share.</summary>
    /// <typeparam name="T">Its class.</typeparam>
    public T Get<T>()
        where T : ScreenPart => _parts.OfType<T>().Single();

    private void Add(ScreenPart part)
    {
        _windowParts.Add(part);
        Gather();
    }

    private void Gather() => _parts = [.. _context.Game.Parts, .. _windowParts];

    // The windows outlive the game they showed, so another character must not find what they kept.
    private void StartOver()
    {
        Gather();
        foreach (ClientWindow window in _windowParts.OfType<ClientWindow>())
        {
            window.Reset();
        }
    }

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
        long snapshots = _session.Replication.SnapshotCount;
        var eventsRead = false;
        _context.Requests.Apply();
        foreach (ScreenPart part in _parts)
        {
            part.BeginFrame();
        }

        while (_events.TryRead(out ClientEvent raised))
        {
            eventsRead = true;
            if (raised is CommandRejectedRaised)
            {
                Refused((CommandRejectionReason)raised.Detail, raised.Message);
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

        bool modalOpen = HasModalOpen();
        bool modalChanged = modalOpen != _context.IsModalOpen;
        _context.IsModalOpen = modalOpen;
        bool noticeExpired = _context.Log.Expire();
        bool snapshotChanged = _hud.Changed(snapshots, ShowsNearbyPlayers());
        if (eventsRead || snapshotChanged || noticeExpired || modalChanged)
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
    private void Refused(CommandRejectionReason reason, string? textKey)
    {
        string? why = textKey is null ? Refusals.Text(_context.Texts, reason) : _context.Texts.Local(textKey, textKey);
        string told = why ?? _context.Texts.Local("ui.refusal.default", "The server refused that.");
        var waiting = false;
        foreach (ScreenPart part in _parts)
        {
            waiting |= part.OnRefused(told);
        }

        if (waiting || why is not null)
        {
            _context.Log.Tell(told);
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

    private bool HasModalOpen()
    {
        foreach (ScreenPart part in _parts)
        {
            if (part is ClientWindow { IsOpen: true, Kind: WindowKind.Modal or WindowKind.Items })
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

    // A module's values read the local player; its actions run as if their key was pressed with no target.
    private void Bind(InterfaceBindings bindings, ClientModel? modules)
    {
        foreach (NamedValue value in modules?.Values ?? [])
        {
            bindings.Values.TryAdd(value.Name, () => _context.Self is { } self ? value.Text(new Components(self)) ?? "" : "");
        }

        foreach (CommandBinding binding in modules?.Bindings ?? [])
        {
            bindings.Actions.TryAdd(binding.Name, () => binding.TryRun(new InputContext(default), _session.Commands));
        }
    }

    private sealed class Components(ReplicaEntity entity) : IComponentSource
    {
        public bool TryGet<T>(out T component)
            where T : unmanaged => entity.TryGet(out component);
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
