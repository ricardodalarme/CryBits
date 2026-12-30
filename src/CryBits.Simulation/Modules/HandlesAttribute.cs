namespace CryBits.Simulation.Modules;

/// <summary>Declares that a system reads a command, so startup can tell when nothing would ever arrive.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class HandlesAttribute(Type command) : Attribute
{
    /// <summary>The command struct.</summary>
    public Type Command => command;
}
