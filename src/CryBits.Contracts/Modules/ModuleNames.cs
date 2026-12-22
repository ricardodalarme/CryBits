namespace CryBits.Contracts.Modules;

/// <summary>The naming rule of everything a module registers.</summary>
public static class ModuleNames
{
    /// <summary>
    /// Refuses a name that is not <c>module.thing</c>, or that takes a prefix reserved for the engine.
    /// </summary>
    /// <exception cref="ModuleException">The name is not allowed.</exception>
    public static void Check(string kind, string name, Type? module) => Registry.CheckName(kind, name, module);
}
