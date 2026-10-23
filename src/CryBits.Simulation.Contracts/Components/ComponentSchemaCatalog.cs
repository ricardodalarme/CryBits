using System.Runtime.CompilerServices;

namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The authoritative registry of every simulation component schema.
/// </summary>
/// <remarks>
/// <para>
/// Each component is registered exactly once with its stable identity, its declared managed size, and
/// its replication policy. Registration asserts that the declared size equals
/// <c>Unsafe.SizeOf&lt;T&gt;()</c> for the registered type, so a component whose layout drifts fails at
/// startup instead of silently changing a persisted or replicated contract.
/// </para>
/// <para>
/// The catalog is immutable after type initialization and safe to read from any thread. It is
/// deliberately a linear scan over a handful of entries: no dictionary lookup is needed on the tick
/// thread.
/// </para>
/// </remarks>
public static class ComponentSchemaCatalog
{
    private static readonly Registration[] Registrations =
    [
        Register<Position>(
            ComponentId.Position,
            nameof(Position),
            36,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<Movement>(
            ComponentId.Movement,
            nameof(Movement),
            32,
            ComponentFlags.Replicated),
        Register<Vitals>(
            ComponentId.Vitals,
            nameof(Vitals),
            16,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<Appearance>(
            ComponentId.Appearance,
            nameof(Appearance),
            24,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<PlayerProfile>(
            ComponentId.PlayerProfile,
            nameof(PlayerProfile),
            88,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<NpcState>(
            ComponentId.NpcState,
            nameof(NpcState),
            40,
            ComponentFlags.ServerOnly),
        Register<PathFollow>(
            ComponentId.PathFollow,
            nameof(PathFollow),
            24,
            ComponentFlags.ServerOnly),
        Register<Aggro>(
            ComponentId.Aggro,
            nameof(Aggro),
            24,
            ComponentFlags.ServerOnly),
        Register<Combat>(
            ComponentId.Combat,
            nameof(Combat),
            24,
            ComponentFlags.ServerOnly),
        Register<Progression>(
            ComponentId.Progression,
            nameof(Progression),
            40,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<Spawn>(
            ComponentId.Spawn,
            nameof(Spawn),
            40,
            ComponentFlags.ServerOnly),
        Register<ZoneTransfer>(
            ComponentId.ZoneTransfer,
            nameof(ZoneTransfer),
            44,
            ComponentFlags.ServerOnly),
        Register<InventoryState>(
            ComponentId.Inventory,
            nameof(InventoryState),
            600,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<EquipmentState>(
            ComponentId.Equipment,
            nameof(EquipmentState),
            120,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<HotbarState>(
            ComponentId.Hotbar,
            nameof(HotbarState),
            200,
            ComponentFlags.Replicated | ComponentFlags.Persistent),
        Register<ShopSession>(
            ComponentId.ShopSession,
            nameof(ShopSession),
            20,
            ComponentFlags.Replicated),
    ];

    private static readonly ComponentSchema[] Schemas = BuildSchemas();

    static ComponentSchemaCatalog() => Validate();

    /// <summary>Gets every registered schema in ascending identity order.</summary>
    public static ReadOnlySpan<ComponentSchema> All => Schemas;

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
        var schemas = Schemas;
        for (var index = 0; index < schemas.Length; index++)
        {
            if (schemas[index].Id == id)
            {
                schema = schemas[index];
                return true;
            }
        }

        schema = default;
        return false;
    }

    /// <summary>Verifies every catalog invariant and re-checks every registered component size.</summary>
    /// <exception cref="InvalidOperationException">A catalog invariant is violated.</exception>
    /// <remarks>
    /// The catalog validates itself during type initialization; this method exists so a composition root
    /// or a test can state the invariant explicitly.
    /// </remarks>
    public static void Validate()
    {
        for (var index = 0; index < Registrations.Length; index++)
        {
            var registration = Registrations[index];
            var schema = registration.Schema;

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

            if ((schema.Flags & (ComponentFlags.Replicated | ComponentFlags.ServerOnly)) ==
                (ComponentFlags.Replicated | ComponentFlags.ServerOnly))
            {
                throw new InvalidOperationException(
                    $"Component '{schema.Name}' cannot be both replicated and server-only.");
            }

            var measured = registration.Measure();
            if (measured != schema.Size)
            {
                throw new InvalidOperationException(
                    $"Component '{schema.Name}' declares {schema.Size} bytes but measures {measured} bytes.");
            }

            for (var other = index + 1; other < Registrations.Length; other++)
            {
                var candidate = Registrations[other].Schema;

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

    private static ComponentSchema[] BuildSchemas()
    {
        var schemas = new ComponentSchema[Registrations.Length];

        for (var index = 0; index < schemas.Length; index++)
        {
            schemas[index] = Registrations[index].Schema;
        }

        return schemas;
    }

    private static Registration Register<T>(ushort id, string name, int declaredSize, ComponentFlags flags)
        where T : unmanaged
    {
        if (Unsafe.SizeOf<T>() != declaredSize)
        {
            throw new InvalidOperationException(
                $"Component '{name}' declares {declaredSize} bytes but {typeof(T).Name} measures {Unsafe.SizeOf<T>()} bytes.");
        }

        return new Registration(new ComponentSchema(id, name, declaredSize, flags), static () => Unsafe.SizeOf<T>());
    }

    /// <summary>One catalog entry: the public schema plus a way to re-measure the component size.</summary>
    private readonly struct Registration
    {
        public Registration(ComponentSchema schema, Func<int> measure)
        {
            Schema = schema;
            Measure = measure;
        }

        public ComponentSchema Schema { get; }

        public Func<int> Measure { get; }
    }
}
