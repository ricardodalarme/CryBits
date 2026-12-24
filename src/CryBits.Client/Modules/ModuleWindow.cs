using CryBits.Client.Screens;

namespace CryBits.Client.Modules;

/// <summary>A window added with <see cref="ClientBuilder.AddWindow"/>.</summary>
/// <param name="Name">The window's namespaced name, such as <c>mining.window</c>.</param>
/// <param name="Module">The module that added it.</param>
/// <param name="BuiltIn">Whether it is one of the engine's own windows.</param>
/// <param name="Create">Makes the window for one client.</param>
public sealed record ModuleWindow(string Name, string Module, bool BuiltIn, Func<ScreenContext, ClientWindow> Create);
