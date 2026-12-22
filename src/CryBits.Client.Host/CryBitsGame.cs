using CryBits.Client.Composition.Session;
using Microsoft.Xna.Framework;

namespace CryBits.Client.Host;

/// <summary>The game window. One update order: input, network, interface; then the world and interface draw.</summary>
internal sealed class CryBitsGame : Game
{
    private readonly ClientGraph _client;
    private readonly GraphicsDeviceManager _graphics;
    private Task<ClientCommandResult>? _login;

    public CryBitsGame(LaunchOptions options, ClientGraph client)
    {
        _client = client;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = options.Size.Width,
            PreferredBackBufferHeight = options.Size.Height,
        };
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "CryBits";
        if (options.User is { } user && options.Password is { } password)
        {
            _login = _client.Session.LoginAsync(user, password);
        }
    }

    protected override void Update(GameTime gameTime)
    {
        _client.Session.Pump();
        if (_login is { IsCompleted: true })
        {
            Window.Title = "CryBits - " + (_login.Result.Error ?? "connected");
            _login = null;
        }

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.Black);
        base.Draw(gameTime);
    }
}
