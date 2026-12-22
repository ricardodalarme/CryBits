using System.Collections.ObjectModel;
using System.Reflection;

namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The immutable scheduling contract of one system instance.
/// </summary>
/// <remarks>
/// <para>
/// A descriptor is built once at startup, from <see cref="SystemAttribute"/> and the system instance. The
/// graph validates it and the scheduler executes it without reflecting again; reflection is confined to
/// <see cref="FromInstance(ISystem)"/>.
/// </para>
/// <para>
/// The declared arrays are copied and exposed read-only, so neither the attribute instance nor a caller can
/// mutate a descriptor after the graph validated it. A type declared twice inside one list is recorded
/// once, at its first declaration position.
/// </para>
/// <para>
/// A type that is both read and written is legal and is reported through <see cref="ReadWriteOverlap"/>.
/// The overlap is recorded rather than rejected because a read-modify-write of a component is a normal
/// system shape.
/// </para>
/// </remarks>
public sealed class SystemDescriptor
{
    private static readonly ReadOnlyCollection<Type> NoTypes = Array.AsReadOnly(Type.EmptyTypes);

    private readonly ReadOnlyCollection<Type> _reads;
    private readonly ReadOnlyCollection<Type> _writes;
    private readonly ReadOnlyCollection<Type> _after;
    private readonly ReadOnlyCollection<Type> _before;
    private readonly ReadOnlyCollection<Type> _readWriteOverlap;

    /// <summary>Builds the descriptor of a system instance from its <see cref="SystemAttribute"/>.</summary>
    /// <param name="instance">The system instance whose type declares the attribute.</param>
    /// <returns>The immutable descriptor of the instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The system type does not declare a single [System] attribute.</exception>
    /// <remarks>
    /// This is the only place in the scheduling surface that reflects over a system type. Call it once,
    /// when the graph is assembled.
    /// </remarks>
    public static SystemDescriptor FromInstance(ISystem instance) =>
        FromInstance(instance, name: null, stage: null, enforceWrites: false);

    /// <summary>
    /// Builds the descriptor of a system, naming it from the place that registers it instead of its
    /// attribute.
    /// </summary>
    /// <param name="instance">The system instance whose type declares the attribute.</param>
    /// <param name="name">The name, or <see langword="null"/> to take the attribute's.</param>
    /// <param name="stage">The stage, or <see langword="null"/> to take the attribute's.</param>
    /// <param name="enforceWrites">Whether a write to an undeclared component throws.</param>
    /// <param name="alsoRunsAfter">Names to run after that the program adds to the attribute's.</param>
    /// <returns>The immutable descriptor of the instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The system type does not declare a single [System] attribute.</exception>
    public static SystemDescriptor FromInstance(
        ISystem instance,
        string? name,
        string? stage,
        bool enforceWrites,
        IReadOnlyList<string>? alsoRunsAfter = null)
    {
        ArgumentNullException.ThrowIfNull(instance);

        var type = instance.GetType();
        var attribute = type.GetCustomAttribute<SystemAttribute>(inherit: false);
        if (attribute is null)
        {
            throw new InvalidOperationException(
                $"The system type {Describe(type)} must declare a [System] attribute with its phase and component contract.");
        }

        return new SystemDescriptor(
            instance,
            attribute.Phase,
            attribute.Reads,
            attribute.Writes,
            attribute.After,
            attribute.Before,
            attribute.Cadence,
            name ?? attribute.Name,
            stage ?? attribute.Stage,
            [.. attribute.RunsAfter, .. alsoRunsAfter ?? []],
            attribute.RunsBefore,
            enforceWrites);
    }

    /// <summary>
    /// Returns a copy of this descriptor with additional read and write component types.
    /// </summary>
    /// <param name="alsoReads">Extra component types the system reads, or <see langword="null"/> for none.</param>
    /// <param name="alsoWrites">Extra component types the system writes, or <see langword="null"/> for none.</param>
    /// <returns>A descriptor with the added types, keeping every other declaration.</returns>
    /// <remarks>
    /// A system whose component contract depends on registered handlers uses this once at graph build time,
    /// before the scheduler freezes the descriptor.
    /// </remarks>
    public SystemDescriptor WithAdditionalAccess(
        IReadOnlyList<Type>? alsoReads = null,
        IReadOnlyList<Type>? alsoWrites = null)
    {
        var reads = new Type[_reads.Count + (alsoReads?.Count ?? 0)];
        _reads.CopyTo(reads, 0);
        if (alsoReads is not null)
        {
            for (var index = 0; index < alsoReads.Count; index++)
            {
                reads[_reads.Count + index] = alsoReads[index];
            }
        }

        var writes = new Type[_writes.Count + (alsoWrites?.Count ?? 0)];
        _writes.CopyTo(writes, 0);
        if (alsoWrites is not null)
        {
            for (var index = 0; index < alsoWrites.Count; index++)
            {
                writes[_writes.Count + index] = alsoWrites[index];
            }
        }

        return new SystemDescriptor(
            Instance,
            Phase,
            reads,
            writes,
            [.. _after],
            [.. _before],
            Cadence,
            Name,
            Stage,
            [.. RunsAfter],
            [.. RunsBefore],
            EnforceWrites);
    }

    /// <summary>Creates a descriptor from an explicit contract.</summary>
    /// <param name="instance">The system instance the scheduler runs.</param>
    /// <param name="phase">The phase the system runs in. Must be a defined <see cref="SystemPhase"/>.</param>
    /// <param name="reads">The component types the system reads. A null array means none.</param>
    /// <param name="writes">The component types the system writes. A null array means none.</param>
    /// <param name="after">The system types that must run before this system. A null array means none.</param>
    /// <param name="before">The system types that must run after this system. A null array means none.</param>
    /// <param name="cadence">The every-N tick interval, where one means every tick. Must be positive.</param>
    /// <param name="name">The name other systems order themselves against, or <see langword="null"/>.</param>
    /// <param name="stage">The group the system belongs to, or <see langword="null"/>.</param>
    /// <param name="runsAfter">System or stage names that must run before this system. A null array means none.</param>
    /// <param name="runsBefore">System or stage names that must run after this system. A null array means none.</param>
    /// <param name="enforceWrites">Whether a write to a component outside <paramref name="writes"/> throws.</param>
    /// <exception cref="ArgumentNullException"><paramref name="instance"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="phase"/> is not a defined phase, or <paramref name="cadence"/> is not positive.
    /// </exception>
    /// <exception cref="ArgumentException">A declared array contains a null type.</exception>
    public SystemDescriptor(
        ISystem instance,
        SystemPhase phase = SystemPhase.Simulation,
        Type[]? reads = null,
        Type[]? writes = null,
        Type[]? after = null,
        Type[]? before = null,
        int cadence = 1,
        string? name = null,
        string? stage = null,
        string[]? runsAfter = null,
        string[]? runsBefore = null,
        bool enforceWrites = false)
    {
        ArgumentNullException.ThrowIfNull(instance);

        if ((int)phase is < 0 or > (int)SystemPhase.Persistence)
        {
            throw new ArgumentOutOfRangeException(nameof(phase), phase, "The phase is not a defined SystemPhase.");
        }

        if (cadence < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cadence),
                cadence,
                "The cadence interval must be positive; one means every tick.");
        }

        Instance = instance;
        SystemType = instance.GetType();
        Phase = phase;
        Cadence = cadence;

        _reads = Normalize(reads, nameof(reads));
        _writes = Normalize(writes, nameof(writes));
        _after = Normalize(after, nameof(after));
        _before = Normalize(before, nameof(before));
        _readWriteOverlap = Intersect(_reads, _writes);
        Name = name;
        Stage = stage;
        RunsAfter = Array.AsReadOnly((string[])(runsAfter?.Clone() ?? Array.Empty<string>()));
        RunsBefore = Array.AsReadOnly((string[])(runsBefore?.Clone() ?? Array.Empty<string>()));
        EnforceWrites = enforceWrites;
    }

    /// <summary>The name other systems order themselves against, or <see langword="null"/>.</summary>
    public string? Name { get; }

    /// <summary>The group the system belongs to, or <see langword="null"/>.</summary>
    public string? Stage { get; }

    /// <summary>System or stage names that must run before this system, in the same phase.</summary>
    public IReadOnlyList<string> RunsAfter { get; }

    /// <summary>System or stage names that must run after this system, in the same phase.</summary>
    public IReadOnlyList<string> RunsBefore { get; }

    /// <summary>Whether a write to a component outside <see cref="Writes"/> throws.</summary>
    public bool EnforceWrites { get; }

    /// <summary>The system instance the scheduler runs.</summary>
    public ISystem Instance { get; }

    /// <summary>The concrete system type, which is also the identity used by ordering constraints.</summary>
    public Type SystemType { get; }

    /// <summary>The phase the system runs in.</summary>
    public SystemPhase Phase { get; }

    /// <summary>The component types the system reads.</summary>
    public IReadOnlyList<Type> Reads => _reads;

    /// <summary>The component types the system writes.</summary>
    /// <remarks>
    /// Two systems writing the same component in the same phase must be orderable, otherwise the graph
    /// rejects the plan as ambiguous.
    /// </remarks>
    public IReadOnlyList<Type> Writes => _writes;

    /// <summary>The system types that must run before this system, in the same phase.</summary>
    public IReadOnlyList<Type> After => _after;

    /// <summary>The system types that must run after this system, in the same phase.</summary>
    public IReadOnlyList<Type> Before => _before;

    /// <summary>The every-N tick interval, where one means every tick.</summary>
    public int Cadence { get; }

    /// <summary>The types this system both reads and writes, in write-declaration order.</summary>
    /// <remarks>
    /// The overlap is informational: the graph allows it and neither the scheduler nor the graph treats it
    /// as an error.
    /// </remarks>
    public IReadOnlyList<Type> ReadWriteOverlap => _readWriteOverlap;

    /// <summary>Gets the diagnostic name of a type.</summary>
    private static string Describe(Type type) => type.FullName ?? type.Name;

    /// <summary>Copies a declared array, dropping duplicates and rejecting null entries.</summary>
    private static ReadOnlyCollection<Type> Normalize(Type[]? declared, string parameterName)
    {
        if (declared is null || declared.Length == 0)
        {
            return NoTypes;
        }

        var unique = new List<Type>(declared.Length);
        for (var i = 0; i < declared.Length; i++)
        {
            var type = declared[i];
            if (type is null)
            {
                throw new ArgumentException(
                    $"The {parameterName} declaration at index {i} is null.",
                    parameterName);
            }

            if (!unique.Contains(type))
            {
                unique.Add(type);
            }
        }

        return unique.AsReadOnly();
    }

    /// <summary>Builds the read-write overlap in write order.</summary>
    private static ReadOnlyCollection<Type> Intersect(
        ReadOnlyCollection<Type> reads,
        ReadOnlyCollection<Type> writes)
    {
        var shared = new List<Type>(writes.Count);
        for (var i = 0; i < writes.Count; i++)
        {
            var type = writes[i];
            if (reads.Contains(type))
            {
                shared.Add(type);
            }
        }

        return shared.Count == 0 ? NoTypes : shared.AsReadOnly();
    }
}
