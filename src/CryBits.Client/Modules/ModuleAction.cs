using CryBits.Client.Input;

namespace CryBits.Client.Modules;

/// <summary>A named input action a module adds with a default key, for a key the player may rebind.</summary>
/// <param name="Name">The action's name, used by binding files and settings.</param>
/// <param name="Key">The default key or button.</param>
/// <param name="Module">The module that added it.</param>
public sealed record ModuleAction(string Name, InputControl Key, string Module);
