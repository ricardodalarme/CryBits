using CryBits.Contracts.Modules;

namespace CryBits.Client.Modules;

/// <summary>The client's frozen module parts: values, bindings, command encoder and event decoder.</summary>
public sealed class ClientModuleHost
{
    /// <summary>Builds the host over a frozen game model.</summary>
    /// <param name="model">The game model with its client part attached.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    public ClientModuleHost(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Model = model;
        Client = model.Client();
        Bridge = new ClientModuleBridge(Client);
        Commands = new ModuleCommandEncoder(model);
        Events = new ModuleEventDecoder(model);
    }

    /// <summary>The frozen game model.</summary>
    public GameModel Model { get; }

    /// <summary>The client values and key bindings of the game's modules.</summary>
    public ClientModel Client { get; }

    /// <summary>Bridges registered module values, actions, widgets, visuals, sounds, and default screens.</summary>
    public ClientModuleBridge Bridge { get; }

    /// <summary>The encoder for module commands.</summary>
    public ModuleCommandEncoder Commands { get; }

    /// <summary>The decoder for module events.</summary>
    public ModuleEventDecoder Events { get; }

    /// <summary>Runs the registered handler for a decoded module event.</summary>
    /// <param name="value">The decoded event value.</param>
    /// <param name="sink">What the handler can do for the player.</param>
    /// <returns><see langword="true"/> when a handler ran; otherwise the caller may show a fallback.</returns>
    public bool TryHandleEvent(object value, IClientEventSink sink) =>
        Client.TryHandleEvent(value, sink);

    /// <summary>The warnings the model recorded while it was built.</summary>
    public IReadOnlyList<string> Warnings => Model.Warnings;

    /// <summary>Loads the shared and client module parts of a game folder.</summary>
    /// <param name="gameFolder">The game folder that holds <c>modules</c>.</param>
    /// <returns>The frozen module host.</returns>
    /// <exception cref="ModuleException">A module file or registration is wrong.</exception>
    public static ClientModuleHost Load(string gameFolder)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameFolder);
        var skipped = new List<string>();
        var assemblies = ModuleFolder.Load(
            gameFolder,
            skipped.Add,
            "CryBits.Simulation",
            "CryBits.Server",
            "CryBits.Persistence");
        var builder = new GameBuilder().Add<RpgShared>();
        foreach (IGameModule module in ModuleFolder.Create<IGameModule>(assemblies))
        {
            builder.Add(module);
        }

        foreach (IClientModule module in ModuleFolder.Create<IClientModule>(assemblies))
        {
            builder.AddClient(module);
        }

        builder.AddClient(new EngineClientModule());
        GameModel model = builder.Build();
        foreach (var file in skipped)
        {
            model.Warn($"Skipped module assembly '{file}': it belongs to the server side.");
        }

        return new ClientModuleHost(model);
    }
}

/// <summary>Attaches the client part to a game even when the game adds no client module.</summary>
internal sealed class EngineClientModule : IClientModule
{
    public void Configure(ClientBuilder client)
    {
    }
}
