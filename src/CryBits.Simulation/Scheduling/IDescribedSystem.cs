namespace CryBits.Simulation.Scheduling;

/// <summary>
/// A system whose component access is only known once the program is built, so it describes itself instead
/// of leaving it to its attribute.
/// </summary>
public interface IDescribedSystem : ISystem
{
    /// <summary>Builds the descriptor the scheduler runs.</summary>
    /// <param name="enforceWrites">Whether the scheduler refuses a write to a component outside the declared access.</param>
    /// <param name="name">Optional system name override.</param>
    /// <param name="stage">Optional stage name override.</param>
    /// <param name="afterNames">Optional system or stage names this system runs after.</param>
    SystemDescriptor CreateDescriptor(
        bool enforceWrites = false,
        string? name = null,
        string? stage = null,
        IReadOnlyList<string>? afterNames = null
    );
}
