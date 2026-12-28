using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Registration;

/// <summary>Declares every built-in interface name the engine windows bind.</summary>
internal static class RpgWindowNames
{
    /// <summary>Adds the built-in window names to a game model.</summary>
    /// <param name="game">The game builder.</param>
    internal static void Add(GameBuilder game)
    {
        foreach (var name in BuiltInWindowNames.Values)
        {
            game.AddWindowValue(name);
        }

        foreach (var name in BuiltInWindowNames.Percents)
        {
            game.AddWindowPercent(name);
        }

        foreach (var name in BuiltInWindowNames.VisibleFlags)
        {
            game.AddWindowFlag(name);
        }

        foreach (var name in BuiltInWindowNames.Actions)
        {
            game.AddWindowAction(name);
        }

        foreach (var name in BuiltInWindowNames.Lists)
        {
            game.AddWindowList(name);
        }
    }
}
