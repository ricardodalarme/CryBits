namespace CryBits.Simulation.Buffers;

/// <summary>
/// A typed, deterministic queue of simulation commands for one tick.
/// </summary>
/// <remarks>
/// <para>
/// Commands are requests, not facts, and they are not closures: every command is a value of its own
/// struct type, stored in a typed list for that type. A command therefore costs no allocation and no
/// boxing, and a replay can read the exact payload it was given.
/// </para>
/// <para>
/// Per-type insertion order is preserved exactly. Cross-type order is the scheduler's responsibility:
/// ingress sorts client commands by <c>(SessionId, Sequence)</c> before adding them, and systems emit in
/// plan order, so commands of different types are appended deterministically. Consumers read one type at
/// a time through <see cref="Get{T}"/> and never depend on the order types were first used.
/// </para>
/// <para>
/// The buffer is owned by the host, not by a system: a system only appends to it. <see cref="Clear"/>
/// is called by the host once the commands of a tick have been consumed.
/// </para>
/// </remarks>
public sealed class CommandBuffer
{
    private readonly TypedStoreSet _store = new();

    /// <summary>The number of pending commands across every command type.</summary>
    public int Count => _store.Count;

    /// <summary>The command types the buffer currently holds, in first-use order.</summary>
    /// <remarks>
    /// The list is a live, read-only view: it grows as new command types are added and empties on
    /// <see cref="Clear"/>. It exists for diagnostics and audit; consuming systems read one type through
    /// <see cref="Get{T}"/>.
    /// </remarks>
    public IReadOnlyList<Type> RegisteredTypes => _store.RegisteredTypes;

    /// <summary>Appends a command to the typed list of its own type.</summary>
    /// <typeparam name="T">The command struct type.</typeparam>
    /// <param name="command">The command to append. It is copied, never captured.</param>
    public void Add<T>(in T command)
        where T : struct => _store.Add(in command);

    /// <summary>Gets the pending commands of one type, in insertion order.</summary>
    /// <typeparam name="T">The command struct type.</typeparam>
    /// <returns>
    /// A span over the pending commands of that type, or an empty span when the buffer either never held
    /// that type or holds none right now. The span is valid until the next <see cref="Add{T}"/> or
    /// <see cref="Clear"/>.
    /// </returns>
    public ReadOnlySpan<T> Get<T>()
        where T : struct => _store.Span<T>();

    /// <summary>Removes every typed list and returns the buffer to empty.</summary>
    /// <remarks>
    /// The typed lists are dropped, not only emptied, so no command of a later tick can observe a value
    /// left behind by an earlier one.
    /// </remarks>
    public void Clear() => _store.Clear();
}
