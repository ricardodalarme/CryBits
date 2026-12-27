using CryBits.Client.Chat;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Content.Catalogs;
using CryBits.Rendering.Views;

namespace CryBits.Client.Screens;

/// <summary>
/// What every window can see, and nothing else. What two windows need beyond this is a small class of its
/// own, reached with <see cref="Shared{T}"/>.
/// </summary>
public sealed class ScreenContext
{
    private readonly Dictionary<Type, object> _shared = [];
    private readonly Func<ContentSnapshot> _content;
    private readonly Action<ScreenPart> _added;

    internal ScreenContext(
        LiveClientSession session,
        ReplicaWorld world,
        ClientUiLocalPlayer player,
        Func<ContentSnapshot> content,
        ClientOptionsStore? options,
        InterfaceBindings bindings,
        Action<ScreenPart> added)
    {
        Session = session;
        World = world;
        Player = player;
        _content = content;
        _added = added;
        Bindings = bindings;
        Texts = new ScreenTexts(content);
        Log = new ChatLog(Changed);
        Options = new ClientPreferences(options, Texts, player);
        Names = new EntityNames(world, content, Texts);
        Requests = new ScreenRequests(Log, Changed);
        Game = new GameSession(this);
    }

    /// <summary>Where the player is: a menu, the character choice or the world.</summary>
    public ClientScreen Screen { get; internal set; } = ClientScreen.Login;

    /// <summary>What is known about the world the player is in.</summary>
    public GameSession Game { get; private set; }

    /// <summary>Raised when <see cref="Game"/> was replaced.</summary>
    internal event Action? GameChanged;

    // Entering and leaving the world both start from nothing; this is the only clean-up of the screens.
    internal void NewGame()
    {
        Game = new GameSession(this, Game.Marks.FogVersion + 1);
        Log.Clear();
        GameChanged?.Invoke();
        Changed();
    }

    /// <summary>The session requests are sent with.</summary>
    public LiveClientSession Session { get; }

    /// <summary>The replicated world.</summary>
    public ReplicaWorld World { get; }

    /// <summary>Who plays.</summary>
    public ClientUiLocalPlayer Player { get; }

    /// <summary>The game's content.</summary>
    public ContentSnapshot Content => _content();

    /// <summary>The player's replicated entity, once in the world.</summary>
    public ReplicaEntity? Self => World.TryGet(Player.Key, out ReplicaEntity? entity) ? entity : null;

    /// <summary>The player's own options.</summary>
    public ClientPreferences Options { get; }

    /// <summary>The game's texts.</summary>
    public ScreenTexts Texts { get; }

    /// <summary>The chat log and the large notices.</summary>
    public ChatLog Log { get; }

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
    public bool IsSet(string flag) => Bindings.TryGetFlag(flag, out Func<bool> value) && value();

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
        if (_shared.TryGetValue(typeof(T), out object? existing))
        {
            return (T)existing;
        }

        T made = create(this);
        _shared.Add(typeof(T), made);
        if (made is ScreenPart part)
        {
            _added(part);
        }

        return made;
    }
}
