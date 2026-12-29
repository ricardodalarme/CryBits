using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Modules;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Commands;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Startup;

/// <summary>
/// The windows of one client. It feeds them frames and events and puts their names together for the
/// screen files; it has no drawing in it, so it can be tested without a window.
/// </summary>
public sealed class ScreenList
{
    private readonly List<ScreenPart> _windowParts = [];
    private readonly IReadOnlyList<ModuleState> _stateFactories;
    private readonly List<ScreenPart> _stateParts = [];

    // The parts of the current game, then the windows: what is fed each frame.
    private ScreenPart[] _parts = [];
    private readonly ClientEventReader _events;
    private readonly ClientModel _model;
    private readonly HudWatch _hud;
    private readonly ServerConnection _session;
    private readonly ICommandSink _commands;

    /// <summary>Creates the windows.</summary>
    /// <param name="session">The session the actions use.</param>
    /// <param name="runtime">The runtime whose events fill the chat log.</param>
    /// <param name="world">The replicated world.</param>
    /// <param name="player">Who plays.</param>
    /// <param name="content">The game's content.</param>
    /// <param name="options">The user options file store, or <see langword="null"/> for in-memory defaults.</param>
    /// <param name="modules">The game's client modules, or <see langword="null"/> for the built-in windows alone.</param>
    public ScreenList(
        ServerConnection session,
        ClientRuntime runtime,
        ReplicaWorld world,
        ClientUiLocalPlayer player,
        Func<ContentSnapshot> content,
        ClientOptionsStore? options = null,
        ClientModel? modules = null
    )
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var model = modules ?? BuiltInWindows.Alone();
        var defaultBindings = InputActionMap.Default;
        var actions = new List<InputAction>(InputActions.All);
        foreach (var binding in model.Bindings)
        {
            AddAction(new InputAction(binding.Name), binding.Key);
        }

        foreach (var binding in model.Actions)
        {
            AddAction(new InputAction(binding.Name), binding.Key);
        }

        void AddAction(InputAction action, InputControl control)
        {
            if (actions.Contains(action))
            {
                return;
            }

            actions.Add(action);
            if (!defaultBindings.IsBound(action))
            {
                defaultBindings = defaultBindings.WithBinding(action, control);
            }
        }

        _session = session;
        _commands = new ModuleCommandSink(session.Commands);
        _model = model;
        _events = runtime.Events.Subscribe();
        _stateFactories = model.States;
        Context = new ScreenContext(session, world, player, content, options, defaultBindings, actions, Bindings, Add);
        Context.StatesChanged += StartOver;
        _hud = new HudWatch(Context);
        CreateStates();
        foreach (var window in model.Windows)
        {
            Add(window.Create(Context));
        }

        Gather();
        Bind(Bindings);
        Bind(Bindings, modules);
    }

    /// <summary>What every window can see.</summary>
    public ScreenContext Context { get; }

    /// <summary>The names screen files can use.</summary>
    public InterfaceBindings Bindings { get; } = new();

    /// <summary>The player's options.</summary>
    public ClientPreferences Preferences => Context.Options;

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Player => Context.Self;

    /// <summary>Where the player is.</summary>
    public ClientScreen Screen => Context.Screen;

    /// <summary>The per-world state of one feature. Read it again after entering or leaving.</summary>
    /// <typeparam name="T">The state's class.</typeparam>
    public T State<T>()
        where T : class => Context.State<T>();

    /// <summary>One window, or one of the small classes windows share.</summary>
    /// <typeparam name="T">Its class.</typeparam>
    public T Get<T>()
        where T : ScreenPart => _parts.OfType<T>().Single();

    private void Add(ScreenPart part)
    {
        if (part is ClientWindow window)
        {
            Context.AddWindow(window);
        }

        _windowParts.Add(part);
        Gather();
    }

    private void CreateStates()
    {
        _stateParts.Clear();
        Context.ClearStates();
        foreach (var factory in _stateFactories)
        {
            var state = factory.Create(Context);
            Context.AddState(factory.StateType, state);
            if (state is ScreenPart part)
            {
                _stateParts.Add(part);
            }
        }
    }

    private void Gather() => _parts = [.. _stateParts, .. _windowParts];

    // The windows outlive the game they showed, so another character must not find what they kept.
    private void StartOver()
    {
        CreateStates();
        Gather();
        foreach (var window in _windowParts.OfType<ClientWindow>())
        {
            window.Reset();
        }
    }

    /// <summary>Tells every window that a screen file was put on display.</summary>
    /// <param name="screen">The screen's name.</param>
    /// <param name="ui">The interface showing it.</param>
    public void Shown(string screen, GumInterface ui)
    {
        foreach (var window in _parts.OfType<ClientWindow>())
        {
            window.Shown(screen, ui);
        }
    }

    /// <summary>Applies completed requests on this thread and collects what happened since the last frame.</summary>
    public void Update()
    {
        var snapshots = _session.Replication.SnapshotCount;
        var eventsRead = false;
        Context.Requests.Apply();
        foreach (var part in _parts)
        {
            part.BeginFrame();
        }

        while (_events.TryRead(out var raised))
        {
            eventsRead = true;
            if (raised is CommandRejectedRaised rejected)
            {
                Refused(rejected.Reason, rejected.Message);
                continue;
            }

            _model.ReadClientEvent(raised, Context);
        }

        foreach (var part in _parts)
        {
            part.Update();
        }

        var modalOpen = HasModalOpen();
        var modalChanged = modalOpen != Context.IsModalOpen;
        Context.IsModalOpen = modalOpen;
        var noticeExpired = Context.State<ChatLog>().Expire();
        var snapshotChanged = _hud.Changed(snapshots, ShowsNearbyPlayers());
        if (eventsRead || snapshotChanged || noticeExpired || modalChanged)
        {
            Context.Changed();
        }
    }

    /// <summary>Gives the windows a frame's keys while playing, and opens and closes them.</summary>
    /// <param name="keys">This frame's keys.</param>
    public KeyReach ReadKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ClientWindow[] windows = [.. _parts.OfType<ClientWindow>()];
        foreach (var window in windows)
        {
            if (window.ReadCapturedKeys(keys))
            {
                return KeyReach.Captured;
            }
        }

        foreach (var window in windows)
        {
            if (window.ToggleAction != InputAction.None && keys.WasPressed(window.ToggleAction))
            {
                window.IsOpen = !window.IsOpen;
            }
        }

        var itemWindows = windows.Any(static window => window is { IsOpen: true, Kind: WindowKind.Items });
        var modal = itemWindows || windows.Any(static window => window is { IsOpen: true, Kind: WindowKind.Modal });
        if (itemWindows)
        {
            GridKeys.Read(keys, ItemGrids.Of(Context));
            foreach (var window in windows)
            {
                window.ReadItemKeys(keys);
            }
        }
        else
        {
            foreach (var window in windows.Where(static window => window.IsOpen))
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

        foreach (var window in windows)
        {
            window.ReadWorldKeys(keys);
        }

        return KeyReach.Free;
    }

    /// <summary>Gives the windows the keys that work whenever no text box has the keyboard.</summary>
    /// <param name="keys">This frame's keys.</param>
    public void ReadAlwaysKeys(ScreenKeys keys)
    {
        foreach (var window in _parts.OfType<ClientWindow>())
        {
            window.ReadAlwaysKeys(keys);
        }
    }

    /// <summary>Closes every window that can be closed, as Escape does.</summary>
    public void CloseAll()
    {
        foreach (var window in _parts.OfType<ClientWindow>())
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
        var why = textKey is null
            ? Refusals.Text(Context.Texts, reason, _model.Refusals)
            : Refusals.Text(Context.Texts, textKey, _model.Refusals);
        var told = why ?? Context.Texts.Local("ui.refusal.default", "The server refused that.");
        var waiting = false;
        foreach (var part in _parts)
        {
            waiting |= part.OnRefused(told);
        }

        if (waiting || why is not null)
        {
            Context.State<ChatLog>().Tell(told);
        }
    }

    private bool ShowsNearbyPlayers()
    {
        foreach (var part in _parts)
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
        foreach (var part in _parts)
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
        foreach (var part in _parts)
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
        foreach (var value in modules?.Values ?? [])
        {
            bindings.Values.TryAdd(value.Name, () =>
                Context.Self is { } self ? value.Text(new Components(self)) ?? "" : ""
            );
        }

        foreach (var binding in modules?.Bindings ?? [])
        {
            bindings.Actions.TryAdd(binding.Name, () => binding.TryRun(new InputContext(default), _commands));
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
        foreach (var part in _parts)
        {
            if (resolve(part) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
