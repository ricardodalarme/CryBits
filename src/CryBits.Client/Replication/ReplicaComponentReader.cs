using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Rendering.Views;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace CryBits.Client.Replication;

/// <summary>
/// Reads the component sets of snapshots into the component structs of a game.
/// </summary>
/// <remarks>
/// <para>
/// A component set is a sequence of <c>u16 id, u16 length, bytes[length]</c> entries. Each component travels as
/// its <see cref="ClientWire{T}"/> says, which the server writes with, so a component needs nothing here.
/// </para>
/// <para>
/// An unknown id or a malformed body is dropped and the rest is kept, so a newer server can add a component
/// without breaking an older client. A truncated entry header ends the scan.
/// </para>
/// </remarks>
public sealed class ReplicaComponentReader : IReplicaComponentReader
{
    private const int EntryHeaderSize = 4;

    private readonly Dictionary<ushort, Func<ReadOnlySpan<byte>, ReplicaComponent?>> _readers = [];

    /// <summary>Creates a reader for the components of a game.</summary>
    /// <param name="game">The game whose seen components are read.</param>
    public ReplicaComponentReader(GameModel game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.VisitComponents(new Readers(this, [.. game.OwnerComponents, .. game.PublicComponents]));
    }

    /// <summary>The reader for the engine's own components.</summary>
    public static ReplicaComponentReader Default { get; } = new(RpgShared.Model);

    /// <inheritdoc />
    public ReplicaComponentSet Read(ReadOnlySpan<byte> components)
    {
        var read = ImmutableArray.CreateBuilder<ReplicaComponent>();
        var offset = 0;
        while (components.Length - offset >= EntryHeaderSize)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(components[offset..]);
            ushort length = BinaryPrimitives.ReadUInt16LittleEndian(components[(offset + sizeof(ushort))..]);
            offset += EntryHeaderSize;

            if (length > components.Length - offset)
            {
                break;
            }

            if (_readers.TryGetValue(id, out var reader) && reader(components.Slice(offset, length)) is { } component)
            {
                read.Add(component);
            }

            offset += length;
        }

        return new ReplicaComponentSet(read.ToImmutable());
    }

    private static ReplicaComponent? ReadOne<T>(ReadOnlySpan<byte> body)
        where T : unmanaged
    {
        var wire = ClientWire<T>.Instance;
        T value = default;
        if (!wire.TryRead(body, ref value))
        {
            return null;
        }

        if (!wire.SendsChanges)
        {
            return new ReplicaComponent(value);
        }

        // Changes are read over what the entity holds, which is known only when the record is applied.
        var kept = body.ToArray();
        return new ReplicaComponent(typeof(T), held =>
        {
            T next = held is T current ? current : default;
            _ = wire.TryRead(kept, ref next);
            return next;
        });
    }

    private sealed class Readers(ReplicaComponentReader reader, HashSet<ushort> seen) : IComponentVisitor
    {
        public void Component<T>(string name, ushort number)
            where T : unmanaged
        {
            if (seen.Contains(number))
            {
                reader._readers[number] = ReadOne<T>;
            }
        }
    }
}
