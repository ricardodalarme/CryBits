namespace CryBits.Simulation.Tests.Ecs;

/// <summary>A minimal unmanaged component used by the ECS core tests.</summary>
internal readonly record struct TestPosition(int X, int Y);

/// <summary>A second minimal unmanaged component used to exercise multi-component queries.</summary>
internal readonly record struct TestVelocity(int Dx, int Dy);

/// <summary>A third minimal unmanaged component used to exercise three-component queries.</summary>
internal readonly record struct TestHealth(int Hp);
