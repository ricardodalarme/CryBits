using System.Globalization;

namespace CryBits.Gameplay.Server.Events;

/// <summary>The variable names shared by the commands a maker adds to the chat.</summary>
internal static class ChatCommands
{
    // Whether the running command has done something its player could see, which keeps its cooldown.
    internal const string Shown = "cmd.shown";

    internal static string CooldownKey(Guid definition) =>
        string.Create(CultureInfo.InvariantCulture, $"cd.{definition:N}");
}
