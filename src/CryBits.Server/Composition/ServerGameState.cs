using CryBits.Content.Catalogs;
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
    /// <returns>The loaded game state.</returns>
    /// <exception cref="ModuleException">A module or module definition is wrong.</exception>
    /// <exception cref="InvalidOperationException">The game bundle is missing or broken.</exception>
    public static ServerGameState Load(string? gameFolder)
    {
        var readiness = new ContentReadinessState();
        if (string.IsNullOrWhiteSpace(gameFolder))
        {
            return new ServerGameState(readiness, BuildModel([], []));
        }

        // Modules first: the content may use effect kinds they register.
        GameModel model = LoadModel(gameFolder);
        ContentSnapshot content = GameContent.Load(gameFolder, model.Effects);
        readiness.Publish(content.WithDefinitions(model.LoadDefinitions(gameFolder, content.Definitions)));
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

        GameModel model = LoadModel(gameFolder);
        definitions = model.LoadDefinitions(gameFolder, content.Definitions);
        return model;
    }

    private static GameModel LoadModel(string gameFolder)
    {
        var skipped = new List<string>();
        IReadOnlyList<System.Reflection.Assembly> assemblies =
            ModuleFolder.Load(gameFolder, skipped.Add, "CryBits.Client", "CryBits.Rendering");
        GameModel model = BuildModel(assemblies, skipped);
        if (assemblies.Count > 0)
        {
            model.Warn(
                $"Running {assemblies.Count} module assemblies from '{Path.Combine(gameFolder, ModuleFolder.Name)}' "
                + "with full trust: they can do anything this program can (ADR-074).");
        }

        return model;
    }

    private static GameModel BuildModel(
        IReadOnlyList<System.Reflection.Assembly> assemblies,
        IReadOnlyList<string> skipped)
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
        GameModel model = builder.Build();
        foreach (var file in skipped)
        {
            model.Warn($"Skipped module assembly '{file}': it belongs to the client side.");
        }

        return model;
    }

    /// <summary>Attaches the server part to a game even when the game adds no server module.</summary>
    private sealed class EngineServerModule : IServerModule
    {
        public void Configure(ServerBuilder server)
        {
        }
    }
}
