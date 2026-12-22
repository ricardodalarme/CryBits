namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// Describes the stable identity, managed size, and policy of one component type.
/// </summary>
/// <param name="Id">The stable component identity from <see cref="ComponentId"/>.</param>
/// <param name="Name">The unique, non-empty name of the component type.</param>
/// <param name="Size">The managed size of the component in bytes, equal to <c>Unsafe.SizeOf&lt;T&gt;()</c> for its type.</param>
/// <param name="Flags">The replication and persistence policy.</param>
/// <remarks>
/// A schema is a descriptor, not a component: it is immutable value data that a registry, a snapshot
/// writer, or a content tool can compare against the compiled component types.
/// </remarks>
public readonly record struct ComponentSchema(ushort Id, string Name, int Size, ComponentFlags Flags);
