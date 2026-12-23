using System.Runtime.CompilerServices;

namespace CryBits.Contracts.Components;

/// <summary>
/// The authoritative registry of every simulation component schema.
/// </summary>
/// <remarks>
/// <para>
/// Each component is registered exactly once, in <see cref="ComponentId"/> order, with its stable
/// identity, its declared managed size, and its replication policy. Registration asserts that the
/// declared size equals <c>Unsafe.SizeOf&lt;T&gt;()</c> for the registered type, so a component whose
/// layout drifts fails at startup instead of silently changing a persisted or replicated contract.
/// </para>
/// <para>
/// The catalog is immutable after type initialization and safe to read from any thread. It is
/// deliberately a linear scan over a handful of entries: no dictionary lookup is needed on the tick
/// thread.
/// </para>
/// </remarks>
public static class ComponentSchemaCatalog
{
    private static readonly ComponentSchema[] Registrations =
    [
        Register<Position>(
            ComponentId.Position,
            28,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<Movement>(
            ComponentId.Movement,
            36,
            ComponentFlags.Replicated),
        Register<Vitals>(
            ComponentId.Vitals,
            16,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<Appearance>(
            ComponentId.Appearance,
            40,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<PlayerProfile>(
            ComponentId.PlayerProfile,
            88,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<NpcState>(
            ComponentId.NpcState,
            40,
            ComponentFlags.ServerOnly),
        Register<PathFollow>(
            ComponentId.PathFollow,
            12,
            ComponentFlags.ServerOnly),
        Register<Aggro>(
            ComponentId.Aggro,
            24,
            ComponentFlags.ServerOnly),
        Register<Combat>(
            ComponentId.Combat,
            24,
            ComponentFlags.ServerOnly),
        Register<Progression>(
            ComponentId.Progression,
            168,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<Spawn>(
            ComponentId.Spawn,
            56,
            ComponentFlags.ServerOnly),
        Register<ZoneTransfer>(
            ComponentId.ZoneTransfer,
            44,
            ComponentFlags.ServerOnly),
        Register<InventoryState>(
            ComponentId.Inventory,
            600,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<EquipmentState>(
            ComponentId.Equipment,
            320,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<HotbarState>(
            ComponentId.Hotbar,
            200,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<ShopSession>(
            ComponentId.ShopSession,
            20,
            ComponentFlags.Replicated),
        Register<GroundItem>(
            ComponentId.GroundItem,
            32,
            ComponentFlags.Replicated),
        Register<DialogueSession>(
            ComponentId.DialogueSession,
            28,
            ComponentFlags.ServerOnly),
        Register<QuestLog>(
            ComponentId.QuestLog,
            4608,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<CustomVitals>(
            ComponentId.CustomVitals,
            112,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<MapAreaContact>(
            ComponentId.MapAreaContact,
            4,
            ComponentFlags.ServerOnly),
    ];

    static ComponentSchemaCatalog() => Validate();

    /// <summary>Gets every registered schema in ascending identity order.</summary>
    public static ReadOnlySpan<ComponentSchema> All => Registrations;

    /// <summary>Gets the schema registered for one identity.</summary>
    /// <param name="id">The component identity.</param>
    /// <returns>The registered schema.</returns>
    /// <exception cref="KeyNotFoundException">No schema is registered for <paramref name="id"/>.</exception>
    public static ComponentSchema Get(ushort id)
    {
        if (!TryGet(id, out var schema))
        {
            throw new KeyNotFoundException($"No component schema is registered for identity {id}.");
        }

        return schema;
    }

    /// <summary>Tries to get the schema registered for one identity.</summary>
    /// <param name="id">The component identity.</param>
    /// <param name="schema">The registered schema, or the default value when none is registered.</param>
    /// <returns><see langword="true"/> when a schema is registered for <paramref name="id"/>.</returns>
    public static bool TryGet(ushort id, out ComponentSchema schema)
    {
        var registrations = Registrations;
        for (var index = 0; index < registrations.Length; index++)
        {
            if (registrations[index].Id == id)
            {
                schema = registrations[index];
                return true;
            }
        }

        schema = default;
        return false;
    }

    /// <summary>Verifies every catalog invariant.</summary>
    /// <exception cref="InvalidOperationException">A catalog invariant is violated.</exception>
    /// <remarks>
    /// <para>
    /// The catalog validates itself during type initialization; this method exists so a composition root
    /// or a test can state the invariant explicitly.
    /// </para>
    /// <para>
    /// Validation requires the registered set and order to match the <see cref="ComponentId"/>
    /// constants: exactly one entry per identity, from <see cref="ComponentId.Position"/> through
    /// <see cref="ComponentId.MapAreaContact"/>, in ascending order. It also requires every component to be
    /// exactly one of <see cref="ComponentFlags.Replicated"/> or <see cref="ComponentFlags.ServerOnly"/>,
    /// because the authority boundary is a total decision.
    /// </para>
    /// </remarks>
    public static void Validate()
    {
        if (Registrations.Length != ComponentId.MapAreaContact)
        {
            throw new InvalidOperationException(
                $"The catalog must register one component per identity from {ComponentId.Position} to " +
                $"{ComponentId.MapAreaContact}, but it registers {Registrations.Length} components.");
        }

        for (var index = 0; index < Registrations.Length; index++)
        {
            var schema = Registrations[index];

            if (schema.Id != index + 1)
            {
                throw new InvalidOperationException(
                    $"Component '{schema.Name}' with identity {schema.Id} is registered at index {index}; " +
                    "components must be registered in ascending ComponentId order with no gaps.");
            }

            if (schema.Id == 0)
            {
                throw new InvalidOperationException("Component identity zero is reserved and cannot be registered.");
            }

            if (string.IsNullOrWhiteSpace(schema.Name))
            {
                throw new InvalidOperationException($"Component identity {schema.Id} has an empty name.");
            }

            if (schema.Size <= 0)
            {
                throw new InvalidOperationException(
                    $"Component '{schema.Name}' declares a non-positive size of {schema.Size} bytes.");
            }

            var policy = schema.Flags & (ComponentFlags.Replicated | ComponentFlags.ServerOnly);
            if (policy is not (ComponentFlags.Replicated or ComponentFlags.ServerOnly))
            {
                throw new InvalidOperationException(
                    $"Component '{schema.Name}' must be exactly one of replicated or server-only, but it " +
                    $"declares '{policy}'.");
            }

            for (var other = index + 1; other < Registrations.Length; other++)
            {
                var candidate = Registrations[other];

                if (candidate.Id == schema.Id)
                {
                    throw new InvalidOperationException(
                        $"Component identity {schema.Id} is registered by both '{schema.Name}' and '{candidate.Name}'.");
                }

                if (string.Equals(candidate.Name, schema.Name, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Component name '{schema.Name}' is registered more than once.");
                }
            }
        }
    }

    private static ComponentSchema Register<T>(ushort id, int declaredSize, ComponentFlags flags)
        where T : unmanaged
    {
        var name = typeof(T).Name;

        if (Unsafe.SizeOf<T>() != declaredSize)
        {
            throw new InvalidOperationException(
                $"Component '{name}' declares {declaredSize} bytes but {name} measures {Unsafe.SizeOf<T>()} bytes.");
        }

        return new ComponentSchema(id, name, declaredSize, flags);
    }
}
