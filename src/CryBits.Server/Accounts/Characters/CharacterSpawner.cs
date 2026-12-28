using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.Models;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// Materializes one authenticated character into a zone world.
/// </summary>
/// <remarks>
/// The spawn producer is the one place that turns a validated <see cref="CharacterSpawnRequest"/> into a
/// simulated entity. It is called only by the authoritative tick, assigns every component the character
/// snapshot extraction and replication require, reconciles the zone spatial index, restores the durable
/// party membership, and returns the zone-local handle to the session actor.
/// </remarks>
public interface ICharacterSpawner
{
    /// <summary>Spawns one validated character in a zone.</summary>
    /// <param name="zone">The zone that owns the world.</param>
    /// <param name="content">The pinned content snapshot the zone is simulated against.</param>
    /// <param name="spawn">The validated spawn request.</param>
    /// <param name="tick">The authoritative tick the spawn happens on.</param>
    /// <returns>The zone-local handle, or a stable failure when the character cannot be materialized.</returns>
    Result<EntityHandle> Spawn(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn,
        Tick tick = default
    );

    /// <summary>A player is back to a character that stayed in the world, so nothing is spawned.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="spawn">The validated spawn request.</param>
    void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
}

/// <summary>
/// The production character spawn producer over the simulation world and the world-scoped party registry.
/// </summary>
/// <remarks>
/// <para>
/// The durable placement is used when it belongs to the zone the session entered and its map is part of
/// the pinned content. When the character's saved zone differs from the entry zone, or its map is not part
/// of the live content for that zone, the character enters at its class start map and tile instead. The
/// class definition and map must exist in the pinned content: a missing class or map is an explicit
/// failure, never a defaulted component.
/// </para>
/// <para>
/// A saved position that overlaps a wall is moved to the centre of the nearest open tile. When none is
/// within reach the spawn fails with <see cref="CharacterErrors.NoSpawnTile"/> and leaves no entity
/// behind. Characters do not block each other.
/// </para>
/// <para>
/// Every required player component is added before the entity becomes visible to any query, and the
/// spatial index is reconciled. Any failure after the
/// entity exists destroys it again and removes its spatial entry, so a refused spawn never leaves a
/// half-built player in the world.
/// </para>
/// <para>
/// Durable party membership is restored into the shared world-scoped registry when the registry does not
/// already know the character. The durable party identity is projected deterministically onto the lower
/// 63 bits of a 64-bit FNV-1a hash so the simulation's monotonically allocated party ids remain far from
/// <c>ulong.MaxValue</c>, and every member character identity is projected onto its durable entity key.
/// A party that cannot be restored fails the spawn: entering without the authoritative roster would
/// silently drop party membership. Non-entering members start offline; only the entering character is
/// marked online.
/// </para>
/// </remarks>
public sealed class CharacterSpawner : ICharacterSpawner
{
    private const int FreeSearchRadiusTiles = 8;

    private readonly PartyRegistry? _parties;
    private readonly VariableStore? _variables;
    private readonly TickRate _rate;
    private readonly ILogger<CharacterSpawner> _logger;

    /// <summary>Creates the spawn producer.</summary>
    /// <param name="parties">The world-scoped party registry, or <see langword="null"/> when the host has no parties.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="variables">The variable store restored from saved character variable sections, or <see langword="null"/>.</param>
    /// <param name="rate">The tick rate of the server, or <see cref="TickRate.Default"/>.</param>
    public CharacterSpawner(
        PartyRegistry? parties = null,
        ILogger<CharacterSpawner>? logger = null,
        VariableStore? variables = null,
        TickRate? rate = null
    )
    {
        _rate = rate ?? TickRate.Default;
        _parties = parties;
        _variables = variables;
        _logger = logger ?? NullLogger<CharacterSpawner>.Instance;
    }

    /// <inheritdoc />
    public Result<EntityHandle> Spawn(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn,
        Tick tick = default
    )
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(spawn);

        if (!content.Definitions.Classes.TryGet(spawn.State.ClassId, out var classDefinition))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.ContentNotReadyError("The character class is not part of the pinned content revision.")
            );
        }

        if (ContainsKey(zone, spawn.Key))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.AlreadyOnlineError("The character entity key is already live in the zone.")
            );
        }

        if (!TryResolvePosition(zone, content, spawn, classDefinition, out var position, out var positionError))
        {
            return Result<EntityHandle>.Fail(positionError);
        }

        var walls = new MapWalls(new MapCatalogCollision(content.Maps), position.Map);
        // A bridge that is gone since the character was saved leaves it on the ground.
        if ((walls.FloorsAt(position.Tile) & FloorTiles.Bridge) == 0)
        {
            position = position with { Floor = Floors.Ground };
        }

        var around = new FloorWalls<MapWalls>(walls, position.Floor, walls.FloorsAt(position.Tile));
        if (!FreeMovementKernel.Fits(around, position.World, CharacterBody.Box))
        {
            if (!TryFindFreeTile(walls, position.Tile, out var free))
            {
                return Result<EntityHandle>.Fail(
                    CharacterErrors.NoSpawnTileError(
                        $"No free spawn tile is available for map {position.Map} near {position.Tile}."
                    )
                );
            }

            position = position with { World = free.ToWorldCenter(), Floor = Floors.Ground };
        }

        StaffRoleDefinition? staffRole = null;
        if (spawn.StaffRoleId != Guid.Empty)
        {
            foreach (var role in content.Definitions.StaffRoles.All)
            {
                if (role.Id.Value == spawn.StaffRoleId)
                {
                    staffRole = role;
                    break;
                }
            }

            if (staffRole is null)
            {
                _logger.LogWarning(
                    "Character {CharacterId} spawn refused: its staff role {RoleId} is not part of the pinned content revision.",
                    spawn.CharacterId,
                    spawn.StaffRoleId
                );
                return Result<EntityHandle>.Fail(CharacterErrors.MissingRoleError(spawn.StaffRoleId));
            }
        }

        PlayerProfile profile;
        try
        {
            profile = new PlayerProfile(
                FixedString64.From(spawn.State.DisplayName),
                spawn.State.ClassId,
                spawn.AccessLevel,
                StaffRoleProfile.MarkOf(staffRole),
                StaffRoleProfile.ColorOf(staffRole),
                StaffRoleProfile.FlagsOf(staffRole)
            );
        }
        catch (ArgumentException)
        {
            return Result<EntityHandle>.Fail(CharacterErrors.MissingStateError(nameof(CharacterState.DisplayName)));
        }

        var inventory = InventoryState.Empty;
        foreach (var slot in spawn.State.Inventory)
        {
            inventory = inventory.WithSlot(slot.Slot, new ItemStack(slot.Item, slot.Amount));
        }

        var equipment = RestoreEquipment(spawn, content);
        var movement = new MovementState(0, MovementMode.Walk, 0, Moving: false);

        // Everything a save does not replace. The saved sections are applied over it.
        var appearance = new Appearance(classDefinition.Sprite, Palette: 0, Gender: 0, Hair: 0, Body: 0);

        var handle = EntityHandle.None;
        var indexed = false;

        try
        {
            handle = zone.World.Create(spawn.Key);
            var complete =
                zone.World.Add(handle, position)
                & zone.World.Add(handle, movement)
                & zone.World.Add(handle, profile)
                & zone.World.Add(handle, default(VitalPools))
                & zone.World.Add(handle, appearance)
                & zone.World.Add(handle, default(ProgressionState))
                & zone.World.Add(handle, inventory)
                & zone.World.Add(handle, equipment)
                & zone.World.Add(handle, HotbarState.Empty)
                & zone.World.Add(handle, default(ShopSession))
                & zone.World.Add(handle, default(ZoneTransfer))
                & zone.World.Add(handle, default(DialogueSession))
                & zone.World.Add(handle, new AttackState(EntityHandle.None, 0, content.Rules.Combat.AttackCycleTicks))
                & zone.World.Add(handle, CustomVitalsRules.CreateFromContent(content, saved: null))
                & zone.World.Add(handle, new MapAreaContact(0))
                & zone.World.Add(handle, ActiveStatuses.Empty)
                & zone.World.Add(handle, Emote.None)
                & zone.World.Add(handle, default(EventViews))
                & zone.World.Add(handle, default(HiddenNpcs))
                & zone.World.Add(handle, default(TextValues));

            if (!complete)
            {
                Rollback(zone, handle, indexed: false);
                return Result<EntityHandle>.Fail(CharacterErrors.MissingStateError("player components"));
            }

            foreach (var column in zone.World.Components.All)
            {
                if (column.EveryPlayer)
                {
                    column.AddDefault(zone.World, handle);
                }
            }

            if (RestoreSavedSections(zone, content, handle, spawn, tick) is { } unreadable)
            {
                Rollback(zone, handle, indexed: false);
                return Result<EntityHandle>.Fail(CharacterErrors.MissingStateError(unreadable));
            }

            var vitals = zone.World.Read<VitalPools>(handle);
            if (vitals.MaxHp <= 0)
            {
                Rollback(zone, handle, indexed: false);
                return Result<EntityHandle>.Fail(CharacterErrors.MissingStateError(nameof(VitalPools)));
            }

            // A save at no health was written after its death was charged.
            if (vitals.IsDead)
            {
                zone.World.Add(handle, DeathSystem.LoadedDead(content, classDefinition, position.Map));
            }

            KeepLookOfClass(zone.World, handle, classDefinition);
            zone.World.Add(handle, BuildNameStyle(spawn));
            LoggedIn(content, spawn);

            zone.Spatial.Add(handle, position, collidable: false);
            indexed = true;

            _ = _parties?.SetOnline(spawn.Key);

            return Result<EntityHandle>.Ok(handle);
        }
        catch (Exception exception)
            when (exception is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            Rollback(zone, handle, indexed);

            _logger.LogWarning(
                exception,
                "The character {CharacterId} could not be spawned in zone {ZoneId}.",
                spawn.CharacterId,
                zone.Id
            );
            return Result<EntityHandle>.Fail(CharacterErrors.MissingStateError("player world registration"));
        }
    }

    private EquipmentState RestoreEquipment(CharacterSpawnRequest spawn, ContentSnapshot content)
    {
        var result = EquipmentState.Empty;
        foreach (var slot in spawn.State.Equipment)
        {
            if (!slot.IsEmpty)
            {
                result = result.With(slot.Slot, new ItemStack(slot.Item, 1));
            }
        }

        foreach (var slot in spawn.State.CustomEquipment)
        {
            var index = EquipmentSlotCatalog.IndexOf(content.Definitions, slot.SlotKey, slot.Copy);
            if (index is < EquipmentSlotCatalog.BuiltInCapacity or >= EquipmentState.Capacity)
            {
                _logger.LogWarning(
                    "The saved equipment slot '{SlotKey}#{Copy}' of character {CharacterId} is no longer defined by the content and is ignored.",
                    slot.SlotKey,
                    slot.Copy,
                    spawn.CharacterId
                );
                continue;
            }

            result = result.With(index, new ItemStack(slot.Item, 1));
        }

        return result;
    }

    // After a change of class the saved look may not be one the class offers.
    private static void KeepLookOfClass(
        Simulation.Ecs.World world,
        EntityHandle handle,
        ClassDefinition classDefinition
    )
    {
        var look = world.Read<Appearance>(handle).Look;
        if (!look.IsEmpty && !classDefinition.Looks.IsEmpty && !classDefinition.TryGetLook(look.Value, out _))
        {
            using var write = world.Write<Appearance>(handle);
            write.Value = write.Value with { Look = classDefinition.Looks[0].Id };
        }
    }

    /// <inheritdoc />
    public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) => LoggedIn(content, spawn);

    // Tells events that the character joined the game.
    private void LoggedIn(ContentSnapshot content, CharacterSpawnRequest spawn)
    {
        if (_variables is not null)
        {
            EventTriggers.LoggedIn(
                _variables,
                content,
                new EntityKey(spawn.CharacterId),
                isNew: spawn.State.PlayedTicks == 0
            );
        }
    }

    // The title and name colour are remembered as variables, so they are read after those are restored.
    private NameStyle BuildNameStyle(CharacterSpawnRequest spawn)
    {
        var character = new EntityKey(spawn.CharacterId);
        return _variables is null
            ? default
            : new NameStyle(
                FixedString64.From(
                    _variables.GetText(VariableScope.Character, spawn.CharacterId, NameStyle.TitleVariable)
                ),
                (uint)_variables.GetCharacterNumber(character, NameStyle.ColorVariable)
            );
    }

    /// <summary>Applies the saved sections.</summary>
    /// <returns>
    /// The name of a section that cannot be used, or <see langword="null"/>. Entering without it would save
    /// over it, and entering without vitals or progression would invent them.
    /// </returns>
    private string? RestoreSavedSections(
        ZoneState zone,
        ContentSnapshot content,
        EntityHandle handle,
        CharacterSpawnRequest spawn,
        Tick tick
    )
    {
        // The saved section is the truth for this character: values left from an earlier session go.
        _variables?.ClearOwner(VariableScope.Character, spawn.CharacterId);

        var nowUtc = TimeProvider.System.GetUtcNow();
        var away = nowUtc > spawn.State.LastSeenAt ? nowUtc - spawn.State.LastSeenAt : TimeSpan.Zero;
        var scope = new SaveScope(content, tick, _rate.TicksFor(away), (kind, key) =>
            _logger.LogWarning(
                "The saved {Kind} '{Key}' of character {CharacterId} is no longer defined by the content and is ignored.",
                kind,
                key,
                spawn.CharacterId
            )
        );
        foreach (var section in spawn.State.Sections)
        {
            if (string.Equals(section.Name, VariableStore.CharacterSectionName, StringComparison.Ordinal))
            {
                if (
                    _variables is not null
                    && !_variables.TryRestoreCharacterSection(new EntityKey(spawn.CharacterId), section.Data)
                )
                {
                    _logger.LogWarning(
                        "The saved variables of character {CharacterId} could not all be read. What was read is used, the saved data is kept as it is, and changes made to variables in this session are not saved.",
                        spawn.CharacterId
                    );
                }

                continue;
            }

            var saved = new Contracts.Modules.ModuleSaveSection(section.Name, section.Version, section.Data);
            if (
                !zone.World.Components.TryRestoreSaved(zone.World, handle, in scope, saved)
                && zone.World.Components.HasSaved(section.Name)
            )
            {
                _logger.LogError(
                    "The saved section {Section} version {Version} of character {CharacterId} cannot be read, so the character does not enter the world.",
                    section.Name,
                    section.Version,
                    spawn.CharacterId
                );
                return section.Name;
            }
        }

        foreach (var required in (ReadOnlySpan<string>)["rpg.progression", "rpg.vitals"])
        {
            if (!spawn.State.Sections.Any(section => section.Name == required))
            {
                return required;
            }
        }

        return null;
    }

    private static bool TryResolvePosition(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn,
        ClassDefinition classDefinition,
        out Position position,
        out Error error
    )
    {
        position = new Position(spawn.State.Map, spawn.State.World, spawn.State.Facing, spawn.State.Floor);
        error = default;

        if (MapBelongs(content, zone, position.Map))
        {
            return true;
        }

        if (!MapBelongs(content, zone, classDefinition.StartMap))
        {
            error = CharacterErrors.ContentNotReadyError(
                "The class start map is not part of the zone's pinned content revision."
            );
            return false;
        }

        position = new Position(
            classDefinition.StartMap,
            classDefinition.StartPosition.ToWorldCenter(),
            classDefinition.StartDirection
        );
        return true;
    }

    private static bool MapBelongs(ContentSnapshot content, ZoneState zone, MapId map) =>
        !map.IsEmpty && content.Maps.TryGet(map, out var contentMap) && zone.Simulates(contentMap.Definition);

    /// <summary>Finds the open tile nearest to a preferred one, searching outward ring by ring.</summary>
    private static bool TryFindFreeTile(MapWalls walls, TilePosition preferred, out TilePosition tile)
    {
        for (var radius = 0; radius <= FreeSearchRadiusTiles; radius++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                for (var x = -radius; x <= radius; x++)
                {
                    tile = new TilePosition(preferred.X + x, preferred.Y + y);
                    if (
                        Math.Max(Math.Abs(x), Math.Abs(y)) == radius
                        && FreeMovementKernel.Fits(walls, tile.ToWorldCenter(), CharacterBody.Box)
                    )
                    {
                        return true;
                    }
                }
            }
        }

        tile = preferred;
        return false;
    }

    private static bool ContainsKey(ZoneState zone, EntityKey key)
    {
        foreach (var existing in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(existing).Equals(key))
            {
                return true;
            }
        }

        return false;
    }

    private static void Rollback(ZoneState zone, EntityHandle handle, bool indexed)
    {
        if (indexed)
        {
            try
            {
                zone.Spatial.Remove(handle);
            }
            catch (InvalidOperationException)
            {
                // The index already dropped the handle; the extent is still checked for the entity below.
            }
        }

        if (!handle.IsNone)
        {
            _ = zone.World.Destroy(handle);
        }
    }
}
