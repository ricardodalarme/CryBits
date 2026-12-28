using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;

namespace CryBits.Server.Replication;

/// <summary>
/// A client referenced an alias this session never bound to a live entity.
/// </summary>
/// <remarks>
/// The condition is a protocol error, not a programmer error: an update or a despawn for an unknown
/// alias means the peer is referencing replica state it was never sent. It carries
/// <see cref="SnapshotErrorCode.UnknownAlias"/> so the session can frame a structured rejection.
/// </remarks>
public sealed class UnknownAliasException : Exception
{
    /// <summary>Creates an exception for an unbound alias.</summary>
    public UnknownAliasException()
        : this(WireEntityId.None) { }

    /// <summary>Creates an exception with a message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public UnknownAliasException(string message)
        : base(message) { }

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public UnknownAliasException(string message, Exception innerException)
        : base(message, innerException) { }

    /// <summary>Creates an exception for a specific unbound alias.</summary>
    /// <param name="alias">The alias the client referenced.</param>
    public UnknownAliasException(WireEntityId alias)
        : base($"The wire alias {alias} is not bound to a live entity.")
    {
        Alias = alias;
    }

    /// <summary>The alias the client referenced.</summary>
    public WireEntityId Alias { get; } = WireEntityId.None;

    /// <summary>The structured protocol error this condition maps to.</summary>
#pragma warning disable CA1822 // Public API keeps its instance signature.
    public SnapshotErrorCode ErrorCode => SnapshotErrorCode.UnknownAlias;
}

/// <summary>
/// Two live bindings claim the same entity, the same alias, or the same durable key.
/// </summary>
/// <remarks>
/// A collision is an invariant failure in the server, not a client protocol error. It means an
/// alias was reused while still live, or a handle was recycled without releasing its alias.
/// </remarks>
public sealed class AliasCollisionException : Exception
{
    /// <summary>Creates an exception with a message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public AliasCollisionException(string message)
        : base(message) { }
#pragma warning restore CA1822

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public AliasCollisionException(string message, Exception innerException)
        : base(message, innerException) { }
}

/// <summary>
/// The observer has no free wire alias left for a visible entity.
/// </summary>
/// <remarks>
/// Capacity exhaustion is an operational condition: a replication step reports it and defers the
/// entity instead of aborting the tick. <see cref="ObserverAliasTable.TryAssign"/> reports it as
/// <see langword="false"/>; <see cref="ObserverAliasTable.Assign"/> throws this exception.
/// </remarks>
public sealed class AliasCapacityExceededException : Exception
{
    /// <summary>Creates an exception with a message.</summary>
    /// <param name="message">The message that describes the error.</param>
    public AliasCapacityExceededException(string message)
        : base(message) { }

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    /// <param name="message">The message that describes the error.</param>
    /// <param name="innerException">The exception that caused this one.</param>
    public AliasCapacityExceededException(string message, Exception innerException)
        : base(message, innerException) { }

    /// <summary>Creates an exception for a full table.</summary>
    /// <param name="capacity">The capacity that was exhausted.</param>
    public AliasCapacityExceededException(int capacity)
        : base($"The observer alias table is full; all {capacity} aliases are bound to live entities.")
    {
        Capacity = capacity;
    }

    /// <summary>The capacity that was exhausted.</summary>
    public int Capacity { get; }
}
