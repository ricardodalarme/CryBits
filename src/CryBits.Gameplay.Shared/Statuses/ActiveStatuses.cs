using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Statuses;

/// <summary>
/// One active status effect instance carried inside <see cref="ActiveStatuses"/>.
/// </summary>
/// <remarks>
/// Unmanaged and fixed-width so <see cref="ActiveStatuses"/> stays an unmanaged ECS component.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly struct StatusInstance : IEquatable<StatusInstance>
{
    /// <summary>The empty slot sentinel.</summary>
    public static readonly StatusInstance Empty;

    /// <summary>Creates an active status instance.</summary>
    /// <param name="statusId">The status definition identity.</param>
    /// <param name="caster">The entity that applied the status, or <see cref="EntityKey.Empty"/>.</param>
    /// <param name="expiresAtTick">The tick at which the status expires, or zero for permanent until removed.</param>
    /// <param name="nextPulseTick">The next tick at which periodic damage/heal runs, or zero when inactive.</param>
    /// <param name="shieldRemaining">Remaining absorptive shield HP provided by this instance.</param>
    /// <param name="stacks">Stack count (1..99).</param>
    public StatusInstance(
        ContentId<StatusDefinition> statusId,
        EntityKey caster,
        long expiresAtTick,
        long nextPulseTick,
        int shieldRemaining,
        byte stacks
    )
    {
        StatusId = statusId;
        Caster = caster;
        ExpiresAtTick = expiresAtTick;
        NextPulseTick = nextPulseTick;
        ShieldRemaining = Math.Max(0, shieldRemaining);
        Stacks = stacks;
    }

    /// <summary>The status definition identity, or empty when the slot is unused.</summary>
    public ContentId<StatusDefinition> StatusId { get; }

    /// <summary>The entity that applied this status, or <see cref="EntityKey.Empty"/>.</summary>
    public EntityKey Caster { get; }

    /// <summary>The simulation tick when this status expires, or zero if it lasts until removed.</summary>
    public long ExpiresAtTick { get; }

    /// <summary>The simulation tick when the next periodic pulse runs, or zero when none.</summary>
    public long NextPulseTick { get; }

    /// <summary>Remaining absorptive shield hit points.</summary>
    public int ShieldRemaining { get; }

    /// <summary>Current stack count (1..99).</summary>
    public byte Stacks { get; }

    /// <summary>Whether this slot is empty.</summary>
    public bool IsEmpty => StatusId.IsEmpty || Stacks == 0;

    /// <summary>Returns a copy with updated expiration tick.</summary>
    public StatusInstance WithExpiresAt(long expiresAtTick) =>
        new(StatusId, Caster, expiresAtTick, NextPulseTick, ShieldRemaining, Stacks);

    /// <summary>Returns a copy with updated next pulse tick.</summary>
    public StatusInstance WithNextPulse(long nextPulseTick) =>
        new(StatusId, Caster, ExpiresAtTick, nextPulseTick, ShieldRemaining, Stacks);

    /// <summary>Returns a copy with updated remaining shield.</summary>
    public StatusInstance WithShield(int shieldRemaining) =>
        new(StatusId, Caster, ExpiresAtTick, NextPulseTick, shieldRemaining, Stacks);

    /// <summary>Returns a copy with updated stacks, expiration, and shield.</summary>
    public StatusInstance WithStacks(byte stacks, long expiresAtTick, int shieldRemaining) =>
        new(StatusId, Caster, expiresAtTick, NextPulseTick, shieldRemaining, stacks);

    /// <inheritdoc />
    public bool Equals(StatusInstance other) =>
        StatusId == other.StatusId
        && Caster == other.Caster
        && ExpiresAtTick == other.ExpiresAtTick
        && NextPulseTick == other.NextPulseTick
        && ShieldRemaining == other.ShieldRemaining
        && Stacks == other.Stacks;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StatusInstance other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Hash(this);

    internal const int HashSize = StableValueHash.GuidSize + StableValueHash.GuidSize + 8 + 8 + 4 + 1;

    internal static int Hash(StatusInstance instance)
    {
        Span<byte> buffer = stackalloc byte[HashSize];
        Write(buffer, instance);
        return StableValueHash.ToHash(buffer);
    }

    internal static void Write(Span<byte> dst, StatusInstance instance)
    {
        instance.StatusId.Value.TryWriteBytes(dst);
        instance.Caster.Value.TryWriteBytes(dst[StableValueHash.GuidSize..]);
        BinaryPrimitives.WriteInt64LittleEndian(dst[(2 * StableValueHash.GuidSize)..], instance.ExpiresAtTick);
        BinaryPrimitives.WriteInt64LittleEndian(dst[(2 * StableValueHash.GuidSize + 8)..], instance.NextPulseTick);
        BinaryPrimitives.WriteInt32LittleEndian(dst[(2 * StableValueHash.GuidSize + 16)..], instance.ShieldRemaining);
        dst[2 * StableValueHash.GuidSize + 20] = instance.Stacks;
    }

    /// <summary>Compares two status instances for equality.</summary>
    public static bool operator ==(StatusInstance left, StatusInstance right) => left.Equals(right);

    /// <summary>Compares two status instances for inequality.</summary>
    public static bool operator !=(StatusInstance left, StatusInstance right) => !left.Equals(right);
}

/// <summary>
/// Fixed-capacity inline storage of every active status effect on an entity.
/// </summary>
/// <remarks>
/// Every mutation returns a new value; the component stays unmanaged and deterministic.
/// </remarks>
// Statuses are saved by status key with the time they have left. Those that end at logout are not saved.
[Component("rpg.active_statuses", Saved = true, Version = 1, SeenBy = Audience.Everyone)]
public readonly struct ActiveStatuses : IEquatable<ActiveStatuses>, ISavedForm<ActiveStatuses>
{
    /// <summary>Maximum number of concurrent status instances an entity can hold.</summary>
    public const int Capacity = 16;

    private readonly StatusInstanceBuffer _slots;

    private ActiveStatuses(StatusInstanceBuffer slots)
    {
        _slots = slots;
    }

    /// <summary>Gets an empty status container.</summary>
    public static ActiveStatuses Empty => default;

    /// <summary>Gets a read-only view over all <see cref="Capacity"/> slots.</summary>
    public ReadOnlySpan<StatusInstance> Slots => _slots.AsReadOnlySpan();

    /// <summary>Gets the number of occupied status slots.</summary>
    public int ActiveCount
    {
        get
        {
            var count = 0;
            var slots = Slots;
            for (var i = 0; i < slots.Length; i++)
            {
                if (!slots[i].IsEmpty)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Whether no status effects are currently active.</summary>
    public bool IsEmpty => ActiveCount == 0;

    /// <summary>Gets the status instance at <paramref name="index"/>.</summary>
    public StatusInstance GetSlot(int index)
    {
        ValidateIndex(index);
        return _slots[index];
    }

    /// <summary>Returns a new <see cref="ActiveStatuses"/> with one slot replaced.</summary>
    public ActiveStatuses WithSlot(int index, StatusInstance value)
    {
        ValidateIndex(index);
        var copy = _slots;
        copy[index] = value.IsEmpty ? StatusInstance.Empty : value;
        return new ActiveStatuses(copy);
    }

    /// <summary>Returns a new <see cref="ActiveStatuses"/> with one slot cleared.</summary>
    public ActiveStatuses ClearSlot(int index) => WithSlot(index, StatusInstance.Empty);

    /// <summary>Finds the first empty slot index, or -1 if full.</summary>
    public int FindFirstEmpty()
    {
        var slots = Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i].IsEmpty)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Finds the first slot carrying <paramref name="statusId"/>, or -1 if absent.</summary>
    public int FindByStatus(ContentId<StatusDefinition> statusId)
    {
        var slots = Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            if (!slots[i].IsEmpty && slots[i].StatusId == statusId)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Finds the first slot carrying <paramref name="statusId"/> applied by <paramref name="caster"/>, or -1 if absent.</summary>
    public int FindByStatusAndCaster(ContentId<StatusDefinition> statusId, EntityKey caster)
    {
        var slots = Slots;
        for (var i = 0; i < slots.Length; i++)
        {
            if (!slots[i].IsEmpty && slots[i].StatusId == statusId && slots[i].Caster == caster)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Total remaining shield hit points across all active statuses.</summary>
    public int TotalShield
    {
        get
        {
            long sum = 0;
            var slots = Slots;
            for (var i = 0; i < slots.Length; i++)
            {
                if (!slots[i].IsEmpty && slots[i].ShieldRemaining > 0)
                {
                    sum += slots[i].ShieldRemaining;
                }
            }

            return sum > int.MaxValue ? int.MaxValue : (int)sum;
        }
    }

    /// <inheritdoc />
    public bool Equals(ActiveStatuses other) => Slots.SequenceEqual(other.Slots);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ActiveStatuses other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashStatusInstances(Slots);

    private static int HashStatusInstances(ReadOnlySpan<StatusInstance> instances)
    {
        Span<byte> buffer = stackalloc byte[instances.Length * StatusInstance.HashSize];
        for (var i = 0; i < instances.Length; i++)
        {
            StatusInstance.Write(buffer[(i * StatusInstance.HashSize)..], instances[i]);
        }

        return StableValueHash.ToHash(buffer);
    }

    /// <summary>Compares two status containers for equality.</summary>
    public static bool operator ==(ActiveStatuses left, ActiveStatuses right) => left.Equals(right);

    /// <summary>Compares two status containers for inequality.</summary>
    public static bool operator !=(ActiveStatuses left, ActiveStatuses right) => !left.Equals(right);

    private static void ValidateIndex(int index)
    {
        if ((uint)index >= Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(index),
                index,
                $"Status slot index must be in 0..{Capacity - 1}."
            );
        }
    }

    [InlineArray(Capacity)]
    private struct StatusInstanceBuffer
    {
        private StatusInstance _element0;

        public readonly ReadOnlySpan<StatusInstance> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), Capacity);
    }

    /// <inheritdoc />
    public static bool ChangesWithTime(in ActiveStatuses value)
    {
        foreach (var slot in value.Slots)
        {
            if (!slot.IsEmpty && slot.ExpiresAtTick > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public static string Save(in ActiveStatuses value, in SaveScope scope)
    {
        var saved = new JsonArray();
        foreach (var slot in value.Slots)
        {
            if (
                slot.IsEmpty
                || !scope.Content.Definitions.Statuses.TryGet(slot.StatusId, out var definition)
                || (definition.EndTriggers & StatusEndTrigger.Logout) != 0
            )
            {
                continue;
            }

            saved.Add(
                (JsonNode)
                    new JsonObject
                    {
                        ["key"] = definition.Key,
                        ["caster"] = slot.Caster.Value,
                        ["remaining"] =
                            slot.ExpiresAtTick > 0 ? Math.Max(1L, slot.ExpiresAtTick - scope.Now.Value) : 0L,
                        ["shield"] = slot.ShieldRemaining,
                        ["stacks"] = slot.Stacks,
                        ["countsOffline"] = definition.CountsOffline,
                    }
            );
        }

        return new JsonObject { ["statuses"] = saved }.ToJsonString();
    }

    /// <inheritdoc />
    public static ActiveStatuses Load(string data, ActiveStatuses current, in SaveScope scope)
    {
        var result = Empty;
        var slot = 0;
        var now = scope.Now.Value;
        foreach (var saved in SavedJson.Objects(SavedJson.Object(data), "statuses"))
        {
            if (slot >= Capacity)
            {
                break;
            }

            var key = SavedJson.Text(saved, "key");
            StatusDefinition? definition = null;
            foreach (var candidate in scope.Content.Definitions.Statuses.All)
            {
                if (string.Equals(candidate.Key, key, StringComparison.Ordinal))
                {
                    definition = candidate;
                    break;
                }
            }

            var stacks = SavedJson.Number<byte>(saved, "stacks");
            if (definition is null)
            {
                scope.Missing?.Invoke("status", key);
                continue;
            }

            if (stacks == 0)
            {
                continue;
            }

            long expiresAt = 0;
            var left = SavedJson.Number<long>(saved, "remaining");
            if (left > 0)
            {
                if (SavedJson.Flag(saved, "countsOffline"))
                {
                    left -= scope.AwayTicks;
                }

                if (left <= 0)
                {
                    continue;
                }

                expiresAt = After(now, left);
            }

            result = result.WithSlot(
                slot++,
                new StatusInstance(
                    definition.Id,
                    new EntityKey(Guid.Parse(SavedJson.Text(saved, "caster"))),
                    expiresAt,
                    definition.PeriodicIntervalTicks > 0 ? After(now, definition.PeriodicIntervalTicks) : 0L,
                    SavedJson.Number<int>(saved, "shield"),
                    Math.Min(stacks, (byte)StatusDefinition.MaxAllowedStacks)
                )
            );
        }

        return result;
    }

    private static long After(long now, long ticks) => ticks >= long.MaxValue - now ? long.MaxValue : now + ticks;
}
