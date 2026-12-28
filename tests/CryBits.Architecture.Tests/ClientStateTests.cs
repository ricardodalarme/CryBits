using ArchUnitNET.Domain;
using Mono.Cecil;

namespace CryBits.Architecture.Tests;

/// <summary>
/// What the client knows stays apart from how it shows it: the session, prediction, replica, connection and
/// feature state work on a device without a screen, so headless tools read them and not windows.
/// </summary>
public sealed class ClientStateTests
{
    private const string Client = "CryBits.Client";

    private static readonly string[] StateFolders =
    [
        "Session",
        "Prediction",
        "Replication",
        "Connection",
        "Events",
        "Commands",
        "Login",
        "Content",
    ];

    // MonoGame, Gum and the client's own drawing, so none of them comes in through a wrapper.
    private static readonly string[] Presentation =
    [
        "Microsoft.Xna.",
        "Gum.",
        "MonoGameGum.",
        "RenderingLibrary.",
        Client + ".Game.",
        Client + ".MonoGame.",
        Client + ".World.",
        Client + ".Audio.",
        Client + ".Interface.GumInterface",
    ];

    /// <summary>The state folders, the feature states and the runtime use no MonoGame or Gum.</summary>
    [Fact]
    public void Client_state_uses_no_MonoGame_or_Gum()
    {
        IType[] types = [.. ClientTypes()];

        // Whatever a module registers with AddState is guarded without a line here.
        var registered = RegisteredStates();
        Assert.Contains(Client + ".Trade.TradeState", registered);
        Assert.Contains(Client + ".Dialogues.DialogueState", registered);

        string[] broken =
        [
            .. from type in types
            where
                StateFolders.Any(folder => type.FullName.StartsWith($"{Client}.{folder}.", StringComparison.Ordinal))
                || type.FullName == Client + ".Startup.ClientRuntime"
                || registered.Any(state =>
                    type.FullName == state || type.FullName.StartsWith(state + "+", StringComparison.Ordinal)
                )
            from dependency in type.Dependencies
            where Presentation.Any(start => dependency.Target.FullName.StartsWith(start, StringComparison.Ordinal))
            select $"{type.FullName} uses {dependency.Target.FullName}",
        ];

        Assert.True(broken.Length == 0, string.Join(Environment.NewLine, broken.Distinct()));
    }

    /// <summary>Starting the local server is the desktop program's work.</summary>
    [Fact]
    public void The_client_starts_no_program() =>
        Assert.DoesNotContain(ClientTypes().SelectMany(type => type.Dependencies), dependency =>
            dependency.Target.FullName == "System.Diagnostics.Process"
        );

    // Every state a module hands to ClientBuilder.AddState<T>, read from the compiled calls.
    private static string[] RegisteredStates()
    {
        var root = ArchitectureRules.FindRepositoryRoot();
        var project = ArchitectureRules
            .TargetProjects(root)
            .Single(path => Path.GetFileNameWithoutExtension(path) == Client);
        using var module = ModuleDefinition.ReadModule(ArchitectureRules.CompiledPath(root, project));
        var states = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in module.GetTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                foreach (var instruction in method.Body.Instructions)
                {
                    if (
                        instruction.Operand is GenericInstanceMethod call
                        && call.DeclaringType.FullName == Client + ".Modules.ClientBuilder"
                        && call.Name == "AddState"
                        && call.GenericArguments.Count == 1
                    )
                    {
                        states.Add(call.GenericArguments[0].FullName.Replace('/', '+'));
                    }
                }
            }
        }

        return [.. states];
    }

    private static IEnumerable<IType> ClientTypes()
    {
        var root = ArchitectureRules.FindRepositoryRoot();
        var project = ArchitectureRules
            .TargetProjects(root)
            .Single(path => Path.GetFileNameWithoutExtension(path) == Client);
        return FolderCircleTests
            .Load(ArchitectureRules.CompiledPath(root, project))
            .Types.Where(type => type.FullName.StartsWith(Client + ".", StringComparison.Ordinal));
    }
}
