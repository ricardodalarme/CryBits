using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Content.Catalogs;

namespace CryBits.Client.Screens;

/// <summary>
/// What every window can see, and nothing else. What two windows need beyond this is a small class of its
/// own, reached with <see cref="Shared{T}"/>.
/// </summary>
public sealed class ScreenContext
{
    private readonly Dictionary<Type, object> _shared = [];
    private readonly Dictionary<Type, object> _states = [];
    private readonly Dictionary<Type, object> _windows = [];
    private readonly Func<ContentSnapshot> _content;
    private readonly Action<ScreenPart> _added;

    internal ScreenContext(
        ServerConnection session,
        ReplicaWorld world,
        ClientUiLocalPlayer player,
        Func<ContentSnapshot> content,
        ClientOptionsStore? options,
        InputActionMap defaultBindings,
        IReadOnlyList<InputAction> actions,
        InterfaceBindings bindings,
        Action<ScreenPart> added
    )
    {
        Session = session;
        World = world;
        Player = player;
        _content = content;
        _added = added;
        Bindings = bindings;
        Texts = new ScreenTexts(content);
        DefaultBindings = defaultBindings;
        Actions = actions;
        Options = new ClientPreferences(options, Texts, player, defaultBindings);
        Names = new EntityNames(world, content, Texts);
        Requests = new ScreenRequests(State<IScreenMessages>, Changed);
    }

    /// <summary>Where the player is: a menu, the character choice or the world.</summary>
    public ClientScreen Screen { get; internal set; } = ClientScreen.Login;

    /// <summary>Raised when the world states were replaced.</summary>
    internal event Action? StatesChanged;

    // Entering and leaving the world both start from nothing; the window list recreates the states.
    internal void NewGame()
    {
        StatesChanged?.Invoke();
        Changed();
    }

    /// <summary>Starts a fresh set of world states, before each is added with <see cref="AddState"/>.</summary>
    internal void ClearStates() => _states.Clear();

    /// <summary>Adds one fresh world state, reachable with <see cref="State{TState}"/> from later states and windows.</summary>
    /// <param name="type">The registered type of the state.</param>
    /// <param name="state">The fresh instance.</param>
    internal void AddState(Type type, object state)
    {
        _states.Add(type, state);
    }

    /// <summary>Keeps a window so a registered event reader can reach it.</summary>
    /// <param name="window">The window.</param>
    internal void AddWindow(ClientWindow window) => _windows[window.GetType()] = window;

    /// <summary>Every window, in the order they were added.</summary>
    internal IEnumerable<ClientWindow> Windows => _windows.Values.OfType<ClientWindow>();

    /// <summary>A window of the client, for a reader a module registered.</summary>
    /// <typeparam name="T">The window's class.</typeparam>
    /// <returns>The window.</returns>
    /// <exception cref="KeyNotFoundException">No window of that class was added.</exception>
    public T Window<T>()
        where T : ClientWindow =>
        _windows.TryGetValue(typeof(T), out var window)
            ? (T)window
            : throw new KeyNotFoundException($"No window of type {typeof(T).Name} was added.");

    /// <summary>
    /// The per-world state of one feature, made by its module with <c>AddState</c>, or the single state
    /// that implements a small interface a window owns.
    /// </summary>
    /// <typeparam name="TState">The state's class or an interface it implements.</typeparam>
    /// <returns>The current world's state.</returns>
    /// <exception cref="KeyNotFoundException">No module registered a state usable as <typeparamref name="TState"/>.</exception>
    /// <exception cref="InvalidOperationException">More than one registered state is usable as <typeparamref name="TState"/>.</exception>
    public TState State<TState>()
        where TState : class
    {
        if (_states.TryGetValue(typeof(TState), out var exact))
        {
            return (TState)exact;
        }

        TState? found = null;
        foreach (var state in _states.Values)
        {
            if (state is not TState match)
            {
                continue;
            }

            if (found is not null)
            {
                throw new InvalidOperationException($"More than one state is a {typeof(TState).Name}.");
            }

            found = match;
        }

        return found ?? throw new KeyNotFoundException($"No state of type {typeof(TState).Name} was added.");
    }

    /// <summary>The session requests are sent with.</summary>
    public ServerConnection Session { get; }

    /// <summary>The replicated world.</summary>
    public ReplicaWorld World { get; }

    /// <summary>Who plays.</summary>
    public ClientUiLocalPlayer Player { get; }

    /// <summary>The game's content.</summary>
    public ContentSnapshot Content => _content();

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Self => World.TryGet(Player.Key, out var entity) ? entity : null;

    /// <summary>The player's own options.</summary>
    public ClientPreferences Options { get; }

    /// <summary>The bindings a new player starts with, including the game's named actions.</summary>
    public InputActionMap DefaultBindings { get; }

    /// <summary>The actions the settings screen can rebind, engine and game together.</summary>
    public IReadOnlyList<InputAction> Actions { get; }

    /// <summary>The game's texts.</summary>
    public ScreenTexts Texts { get; }

    /// <summary>The names of the items and characters.</summary>
    public EntityNames Names { get; }

    /// <summary>Requests, whose answers are applied on the game thread.</summary>
    public ScreenRequests Requests { get; }

    /// <summary>Whether any modal or item window is currently open on screen.</summary>
    public bool IsModalOpen { get; internal set; }

    private InterfaceBindings Bindings { get; }

    /// <summary>Marks every bound widget for the next refresh.</summary>
    public void Changed() => Bindings.Changed();

    /// <summary>
    /// Whether a named flag of the interface is set, such as <c>window.shop</c>. A part reads another window's
    /// state this way without knowing its class.
    /// </summary>
    /// <param name="flag">The name the screen files use.</param>
    public bool IsSet(string flag) => Bindings.TryGetFlag(flag, out var value) && value();

    /// <summary>
    /// The one instance of a small class two windows need. A <see cref="ScreenPart"/> is also fed frames
    /// and events, before the windows that asked for it.
    /// </summary>
    /// <typeparam name="T">The class.</typeparam>
    /// <param name="create">Makes it the first time.</param>
    public T Shared<T>(Func<ScreenContext, T> create)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(create);
        if (_shared.TryGetValue(typeof(T), out var existing))
        {
            return (T)existing;
        }

        var made = create(this);
        _shared.Add(typeof(T), made);
        if (made is ScreenPart part)
        {
            _added(part);
        }

        return made;
    }
}
