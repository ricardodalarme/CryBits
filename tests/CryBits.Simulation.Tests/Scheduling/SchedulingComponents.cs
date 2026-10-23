namespace CryBits.Simulation.Tests.Scheduling;

/// <summary>A minimal unmanaged component used by the scheduling tests.</summary>
internal readonly record struct SchedulingPosition(int X, int Y);

/// <summary>A second minimal unmanaged component used by the scheduling tests.</summary>
internal readonly record struct SchedulingVelocity(int Dx, int Dy);

/// <summary>A third minimal unmanaged component used by the scheduling tests.</summary>
internal readonly record struct SchedulingHealth(int Hp);

/// <summary>A component type the scheduling fixtures deliberately never register.</summary>
internal readonly record struct SchedulingUnregistered(int Value);
