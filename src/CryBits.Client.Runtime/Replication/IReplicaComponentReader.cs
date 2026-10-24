using CryBits.Presentation.Views;

namespace CryBits.Client.Runtime.Replication;

/// <summary>
/// Decodes the opaque snapshot component set into presentation view values.
/// </summary>
/// <remarks>
/// <para>
/// The protocol codec validates the component set envelope and leaves every component body opaque,
/// because the body format belongs to the replication/component codegen layer. The client therefore
/// needs one projection from body bytes to view state, and this interface is that seam: a build that
/// gains a canonical body codec replaces the implementation without touching the replica, the
/// interpolation, or the UI.
/// </para>
/// <para>
/// Implementations must be total: an unknown component id, a body of the wrong length, or a malformed
/// entry is dropped, never thrown for, and never rejects the snapshot. A protocol the client does not
/// fully understand still renders everything it does understand.
/// </para>
/// </remarks>
public interface IReplicaComponentReader
{
    /// <summary>Projects one encoded component set onto presentation views.</summary>
    /// <param name="components">The encoded component set body, without its length prefix.</param>
    /// <returns>
    /// The view values the set carries. A component that could not be decoded is absent, which is
    /// indistinguishable from a component that was not present.
    /// </returns>
    ReplicaComponentSet Read(ReadOnlySpan<byte> components);
}
