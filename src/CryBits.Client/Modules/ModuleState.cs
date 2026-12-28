using CryBits.Client.Screens;

namespace CryBits.Client.Modules;

/// <summary>A per-world state added with <c>ClientBuilder.AddState</c>.</summary>
/// <param name="StateType">The state's type; windows reach it with <see cref="ScreenContext.State{TState}"/>.</param>
/// <param name="Module">The module that added it.</param>
/// <param name="Create">Makes the state for one client and world.</param>
public sealed record ModuleState(Type StateType, string Module, Func<ScreenContext, object> Create);
