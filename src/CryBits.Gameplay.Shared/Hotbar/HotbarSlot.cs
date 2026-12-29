using System.Buffers.Binary;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Hotbar;

/// <summary>
/// One quick-access binding on the hotbar.
/// </summary>
/// <remarks>
/// <para>
/// A binding names an item and the kind of slot it resolves against. A default value holds no item and
/// resolves against the inventory, which is a safe empty binding.
/// </para>
/// <para>
/// The binding deliberately carries no slot index: its position inside <see cref="HotbarState"/> is the
/// index, so the same binding value stored at two positions represents two different quick-access
/// entries. Callers resolve the target through <see cref="Type"/> and the containing slot index.
/// </para>
/// </remarks>
/// <param name="Item">The bound item, or <see cref="ContentId{T}.Empty"/> when the binding is empty.</param>
/// <param name="Type">The slot kind the binding resolves against.</param>
public readonly record struct HotbarSlot(ContentId<ItemDefinition> Item, SlotType Type)
{
    /// <summary>The empty binding, which holds no item.</summary>
    public static HotbarSlot Empty => default;

    /// <summary>Gets a value indicating whether this binding holds no item.</summary>
    public bool IsEmpty => Item.IsEmpty;

    /// <inheritdoc />
    /// <remarks>
    /// The hash is a process-stable <c>XxHash64</c> over the identity and slot kind, so it is safe to
    /// persist or compare across processes.
    /// </remarks>
    public override int GetHashCode() => Hash(this);

    /// <summary>Hashes one hotbar binding with a process-stable 32-bit digest.</summary>
    internal static int Hash(HotbarSlot slot)
    {
        const int EntrySize = StableValueHash.GuidSize + StableValueHash.Int32Size;
        Span<byte> buffer = stackalloc byte[EntrySize];
        Write(buffer, slot);
        return StableValueHash.ToHash(buffer);
    }

    /// <summary>Hashes an ordered sequence of hotbar bindings with a process-stable 32-bit digest.</summary>
    internal static int HashAll(ReadOnlySpan<HotbarSlot> slots)
    {
        const int EntrySize = StableValueHash.GuidSize + StableValueHash.Int32Size;
        Span<byte> buffer = stackalloc byte[slots.Length * EntrySize];
        for (var index = 0; index < slots.Length; index++)
        {
            Write(buffer[(index * EntrySize)..], slots[index]);
        }

        return StableValueHash.ToHash(buffer);
    }

    private static void Write(Span<byte> destination, HotbarSlot slot)
    {
        slot.Item.Value.TryWriteBytes(destination);
        BinaryPrimitives.WriteInt32LittleEndian(destination[StableValueHash.GuidSize..], (int)slot.Type);
    }
}
