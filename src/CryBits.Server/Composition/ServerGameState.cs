using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Server.World;
using CryBits.Simulation.Modules;

namespace CryBits.Server.Composition;

/// <summary>The game the server runs: live content readiness and the frozen module model.</summary>
/// <remarks>
/// The game model is built once at startup from the game folder's <c>modules</c> folder, then never
/// changes. A bad module or definition stops startup with a message naming the module, file or field.
/// </remarks>
public sealed class ServerGameState
{
    private ServerGameState(ContentReadinessState readiness, GameModel model)
    {
        Readiness = readiness;
        Model = model;
    }

    /// <summary>The live content source the server publishes to its ticks.</summary>
    public ContentReadinessState Readiness { get; }

    /// <summary>The frozen game model: engine components plus every loaded module.</summary>
    public GameModel Model { get; }

    /// <summary>The warnings the model recorded while it was built.</summary>
    public IReadOnlyList<string> Warnings => Model.Warnings;

    /// <summary>Loads the game folder's content and modules, or the engine alone when no game is configured.</summary>
    /// <param name="gameFolder">The compiled game folder, or empty to run no game.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects, or <see langword="null"/> for
    /// <see cref="EffectRegistry.BuiltIn"/>.
    /// </param>
    /// <returns>The loaded game state.</returns>
    /// <exception cref="ModuleException">A module or module definition is wrong.</exception>
    /// <exception cref="InvalidOperationException">The game bundle is missing or broken.</exception>
    public static ServerGameState Load(string? gameFolder, EffectRegistry? effects = null)
    {
        var readiness = new ContentReadinessState();
        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            return new ServerGameState(readiness, BuildModel([]));
        }

        ContentSnapshot content = GameContent.Load(gameFolder, effects);
        GameModel model = LoadModules(gameFolder, content, out DefinitionSet definitions);
        readiness.Publish(content.WithDefinitions(definitions));
        return new ServerGameState(readiness, model);
    }

    /// <summary>Loads the modules of a folder and the definitions they add.</summary>
    /// <param name="gameFolder">The game folder that holds <c>modules</c> and <c>definitions</c>.</param>
    /// <param name="content">The engine definitions module definitions may refer to.</param>
    /// <param name="definitions">The combined definition set on success.</param>
    /// <returns>The frozen game model with its server part attached.</returns>
    /// <exception cref="ModuleException">A module, registration or definition file is wrong.</exception>
    public static GameModel LoadModules(string gameFolder, ContentSnapshot content, out DefinitionSet definitions)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameFolder);
        ArgumentNullException.ThrowIfNull(content);

        IReadOnlyList<System.Reflection.Assembly> assemblies =
            ModuleFolder.Load(gameFolder, "CryBits.Client", "CryBits.Rendering");
        var builder = new GameBuilder().Add<RpgShared>();
        foreach (IGameModule module in ModuleFolder.Create<IGameModule>(assemblies))
        {
            builder.Add(module);
        }

        foreach (IServerModule module in ModuleFolder.Create<IServerModule>(assemblies))
        {
            builder.AddServer(module);
        }

        builder.AddServer(new EngineServerModule());
        GameModel model = builder.Build();
        definitions = model.LoadDefinitions(gameFolder, content.Definitions);
        return model;
    }

    private static GameModel BuildModel(IReadOnlyList<System.Reflection.Assembly> assemblies)
    {
        var builder = new GameBuilder().Add<RpgShared>();
        foreach (IGameModule module in ModuleFolder.Create<IGameModule>(assemblies))
        {
            builder.Add(module);
        }

        foreach (IServerModule module in ModuleFolder.Create<IServerModule>(assemblies))
        {
            builder.AddServer(module);
        }

        builder.AddServer(new EngineServerModule());
        return builder.Build();
    }

    /// <summary>Attaches the server part to a game even when the game adds no server module.</summary>
    private sealed class EngineServerModule : IServerModule
    {
        public void Configure(ServerBuilder server)
        {
        }
    }
}
