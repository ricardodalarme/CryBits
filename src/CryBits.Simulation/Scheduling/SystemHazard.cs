namespace CryBits.Simulation.Scheduling;

/// <summary>
/// A read-after-write hazard the graph detected between two systems it did not order.
/// </summary>
/// <remarks>
/// <para>
/// The graph rejects the unsafe case that breaks determinism outright: two systems of one phase writing the
/// same component without an ordering path between them. A read-after-write pair is reported instead of
/// rejected, because it is legal and only describes the order the phase plan happens to produce. The pair
/// is a fact about the plan, not an error: an auditor or a later debug assertion can confirm the plan order
/// is the intended one.
/// </para>
/// <para>
/// A hazard only exists between two systems of the same phase that no ordering path connects. When an
/// ordering path exists the graph guarantees the writer/reader order, so there is nothing to report.
/// </para>
/// </remarks>
/// <param name="Writer">The system whose write is not ordered against the read.</param>
/// <param name="Reader">The system whose read of the same component is not ordered against the write.</param>
/// <param name="Component">The component that is written and read.</param>
public readonly record struct SystemHazard(Type Writer, Type Reader, Type Component);
