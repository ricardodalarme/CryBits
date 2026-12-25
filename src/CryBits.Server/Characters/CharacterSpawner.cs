using CryBits.Simulation.Systems.Events;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Components;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Persistence.Models;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Systems.Common;
using CryBits.Simulation.Systems.Death;
using CryBits.Simulation.Systems.Statuses;
using CryBits.Simulation.Variables;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Characters;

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
    Result<EntityHandle> Spawn(ZoneState zone, ContentSnapshot content, CharacterSpawnRequest spawn, Tick tick = default);

    /// <summary>A player is back to a character that stayed in the world, so nothing is spawned.</summary>
    /// <param name="content">The pinned content snapshot.</param>
    /// <param name="spawn">The validated spawn request.</param>
    void Returned(ContentSnapshot content, CharacterSpawnRequest spawn)
    {
    }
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
    private readonly ILogger<CharacterSpawner> _logger;

    /// <summary>Creates the spawn producer.</summary>
    /// <param name="parties">The world-scoped party registry, or <see langword="null"/> when the host has no parties.</param>
    /// <param name="logger">The logger, or <see langword="null"/> for a null logger.</param>
    /// <param name="variables">The variable store restored from saved character variable sections, or <see langword="null"/>.</param>
    public CharacterSpawner(
        PartyRegistry? parties = null,
        ILogger<CharacterSpawner>? logger = null,
        VariableStore? variables = null)
    {
        _parties = parties;
        _variables = variables;
        _logger = logger ?? NullLogger<CharacterSpawner>.Instance;
    }

    /// <inheritdoc />
    public Result<EntityHandle> Spawn(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn,
        Tick tick = default)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(spawn);

        if (!content.Definitions.Classes.TryGet(spawn.State.ClassId, out ClassDefinition? classDefinition))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.ContentNotReadyError(
                    "The character class is not part of the pinned content revision."));
        }

        if (ContainsKey(zone, spawn.Key))
        {
            return Result<EntityHandle>.Fail(
                CharacterErrors.AlreadyOnlineError("The character entity key is already live in the zone."));
        }

        if (!TryResolvePosition(zone, content, spawn, classDefinition, out Position position, out Error positionError))
        {
            return Result<EntityHandle>.Fail(positionError);
        }

        var walls = new MapWalls(new MapCatalogCollision(content.Maps), position.Map);
        if (!FreeMovementKernel.Fits(walls, position.World, CharacterBody.Box))
        {
            if (!TryFindFreeTile(walls, position.Tile, out TilePosition free))
            {
                return Result<EntityHandle>.Fail(
                    CharacterErrors.NoSpawnTileError(
                        $"No free spawn tile is available for map {position.Map} near {position.Tile}."));
            }

            position = position with { World = free.ToWorldCenter() };
        }

        PlayerSpawnComponents components = spawn.Components;
        var progression = RestoreProgression(components.Progression, spawn, content);
        var equipment = RestoreEquipment(components.Equipment, spawn, content);
        var movement = new Movement(0, components.Movement.Mode, 0, Moving: false);
        var appearance = new Appearance(
            classDefinition.Sprite,
            Palette: 0,
            Gender: 0,
            Hair: 0,
            Body: 0,
            // After a change of class the saved look may not be one the class offers.
            Look: spawn.State.LookId is { } saved && !classDefinition.Looks.IsEmpty && !classDefinition.TryGetLook(saved, out _)
                ? classDefinition.Looks[0].Id
                : new ContentId<LookDefinition>(spawn.State.LookId ?? Guid.Empty));

        EntityHandle handle = EntityHandle.None;
        var indexed = false;

        try
        {
            handle = zone.World.Create(spawn.Key);
            var complete =
                zone.World.Add(handle, position)
                & zone.World.Add(handle, movement)
                & zone.World.Add(handle, components.Profile)
                & zone.World.Add(handle, components.Vitals)
                & zone.World.Add(handle, appearance)
                & zone.World.Add(handle, progression)
                & zone.World.Add(handle, components.Inventory)
                & zone.World.Add(handle, equipment)
                & zone.World.Add(handle, components.Hotbar)
                & zone.World.Add(handle, default(ShopSession))
                & zone.World.Add(handle, default(ZoneTransfer))
                & zone.World.Add(handle, default(DialogueSession))
                & zone.World.Add(handle, components.QuestLog)
                & zone.World.Add(handle, new Combat(EntityHandle.None, 0, content.Rules.Combat.AttackCooldownTicks))
                & zone.World.Add(handle, BuildCustomVitals(content, spawn))
                & zone.World.Add(handle, new MapAreaContact(0))
                & zone.World.Add(handle, BuildActiveStatuses(content, spawn, tick))
                & zone.World.Add(handle, BuildSpellbook(spawn, tick))
                & zone.World.Add(handle, Casting.Empty)
                & zone.World.Add(handle, Emote.None)
                & zone.World.Add(handle, default(EventViews))
                & zone.World.Add(handle, default(HiddenNpcs))
                & zone.World.Add(handle, default(TextValues));

            // A save at no health was written after its death was charged.
            if (components.Vitals.IsDead)
            {
                complete &= zone.World.Add(handle, DeathSystem.LoadedDead(content, classDefinition, position.Map));
            }

            if (!complete)
            {
                Rollback(zone, handle, indexed: false);
                return Result<EntityHandle>.Fail(
                    CharacterErrors.MissingStateError("player components"));
            }

            RestoreSavedSections(zone, handle, spawn);
            zone.World.Add(handle, BuildNameStyle(spawn));
            LoggedIn(content, spawn);

            zone.Spatial.Add(handle, position, collidable: false);
            indexed = true;

            Result party = RestoreParty(spawn, tick);
            if (party.IsFailure)
            {
                Rollback(zone, handle, indexed);
                return Result<EntityHandle>.Fail(party.Error);
            }

            return Result<EntityHandle>.Ok(handle);
        }
        catch (Exception exception) when (exception is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            Rollback(zone, handle, indexed);

            _logger.LogWarning(
                exception,
                "The character {CharacterId} could not be spawned in zone {ZoneId}.",
                spawn.CharacterId,
                zone.Id);
            return Result<EntityHandle>.Fail(
                CharacterErrors.MissingStateError("player world registration"));
        }
    }

    private CustomVitals BuildCustomVitals(ContentSnapshot content, CharacterSpawnRequest spawn)
    {
        var saved = spawn.State.CustomVitals.IsDefaultOrEmpty
            ? null
            : CustomVitalsRules.ToLookup(
                [.. spawn.State.CustomVitals.Select(static vital => (vital.Key, vital.Value))]);
        foreach (var key in saved?.Keys ?? Enumerable.Empty<string>())
        {
            if (!CustomVitalsRules.TryIndex(content.Definitions, key, out _))
            {
                _logger.LogWarning(
                    "The saved vital '{VitalKey}' of character {CharacterId} is no longer defined by the content and is ignored.",
                    key,
                    spawn.CharacterId);
            }
        }

        return CustomVitalsRules.CreateFromContent(content, saved);
    }

    private static Spellbook BuildSpellbook(CharacterSpawnRequest spawn, Tick tick)
    {
        var book = Spellbook.Empty;
        if (spawn.State.Spells.IsDefaultOrEmpty)
        {
            return book;
        }

        foreach (var saved in spawn.State.Spells)
        {
            // A spell the content no longer defines stays learned, so saving cannot lose it.
            var id = new ContentId<SpellDefinition>(saved.SpellId);
            if (book.TryLearn(id, out var learned))
            {
                var ready = saved.CooldownTicks > 0 ? tick.Value + saved.CooldownTicks : 0;
                book = learned.WithSlot(learned.IndexOf(id), new SpellSlot(id, ready));
            }
        }

        return book;
    }

    private ActiveStatuses BuildActiveStatuses(ContentSnapshot content, CharacterSpawnRequest spawn, Tick tick)
    {
        if (spawn.State.ActiveStatuses.IsDefaultOrEmpty)
        {
            return ActiveStatuses.Empty;
        }

        var nowUtc = TimeProvider.System.GetUtcNow();
        var elapsed = nowUtc > spawn.State.LastSeenAt ? nowUtc - spawn.State.LastSeenAt : TimeSpan.Zero;
        var offlineTicks = new TickRate(20).TicksFor(elapsed);

        var result = ActiveStatuses.Empty;
        var slotIndex = 0;
        foreach (var saved in spawn.State.ActiveStatuses)
        {
            if (slotIndex >= ActiveStatuses.Capacity)
            {
                break;
            }

            var def = StatusRules.FindByKey(content, saved.Key);
            if (def is null)
            {
                _logger.LogWarning(
                    "The saved status '{StatusKey}' of character {CharacterId} is no longer defined by the content and is ignored.",
                    saved.Key,
                    spawn.CharacterId);
                continue;
            }

            long expiresAt = 0;
            if (saved.RemainingTicks > 0)
            {
                var remaining = saved.CountsOffline ? saved.RemainingTicks - offlineTicks : saved.RemainingTicks;
                if (remaining <= 0)
                {
                    continue;
                }

                expiresAt = remaining >= long.MaxValue - tick.Value ? long.MaxValue : tick.Value + remaining;
            }

            var nextPulse = def.PeriodicIntervalTicks > 0
                ? (def.PeriodicIntervalTicks >= long.MaxValue - tick.Value ? long.MaxValue : tick.Value + def.PeriodicIntervalTicks)
                : 0L;
            var stacks = (byte)Math.Clamp(saved.Stacks, (byte)1, (byte)StatusDefinition.MaxAllowedStacks);
            result = result.WithSlot(slotIndex++, new StatusInstance(
                def.Id,
                saved.Caster,
                expiresAt,
                nextPulse,
                saved.ShieldRemaining,
                stacks));
        }

        return result;
    }

    private EquipmentState RestoreEquipment(
        EquipmentState equipment,
        CharacterSpawnRequest spawn,
        ContentSnapshot content)
    {
        if (spawn.State.CustomEquipment.IsDefaultOrEmpty)
        {
            return equipment;
        }

        var result = equipment;
        foreach (var slot in spawn.State.CustomEquipment)
        {
            var index = EquipmentSlotCatalog.IndexOf(content.Definitions, slot.SlotKey, slot.Copy);
            if (index < EquipmentSlotCatalog.BuiltInCapacity || index >= EquipmentState.Capacity)
            {
                _logger.LogWarning(
                    "The saved equipment slot '{SlotKey}#{Copy}' of character {CharacterId} is no longer defined by the content and is ignored.",
                    slot.SlotKey,
                    slot.Copy,
                    spawn.CharacterId);
                continue;
            }

            result = result.With(index, new ItemStack(slot.Item, 1));
        }

        return result;
    }

    private Progression RestoreProgression(
        Progression progression,
        CharacterSpawnRequest spawn,
        ContentSnapshot content)
    {
        if (spawn.State.Stats.IsDefaultOrEmpty)
        {
            return progression;
        }

        var definitions = content.Definitions.Stats;
        var all = definitions.All;
        var custom = progression.CustomStats;
        foreach (var stat in spawn.State.Stats)
        {
            var index = -1;
            for (var candidate = 0; candidate < all.Length && candidate < CryBits.Contracts.Components.StatValues.Capacity; candidate++)
            {
                if (string.Equals(all[candidate].Key, stat.Key, StringComparison.Ordinal))
                {
                    index = candidate;
                    break;
                }
            }

            if (index < 0)
            {
                _logger.LogWarning(
                    "The saved stat '{StatKey}' of character {CharacterId} is no longer defined by the content and is ignored.",
                    stat.Key,
                    spawn.CharacterId);
                continue;
            }

            custom = custom.With(index, stat.Value);
        }

        return progression with { CustomStats = custom };
    }

    /// <inheritdoc />
    public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) => LoggedIn(content, spawn);

    // Tells events that the character joined the game.
    private void LoggedIn(ContentSnapshot content, CharacterSpawnRequest spawn)
    {
        if (_variables is not null)
        {
            EventTriggers.LoggedIn(
                _variables, content, new EntityKey(spawn.CharacterId), isNew: spawn.State.PlayedTicks == 0);
        }
    }

    // The title and name colour are remembered as variables, so they are read after those are restored.
    private NameStyle BuildNameStyle(CharacterSpawnRequest spawn)
    {
        var character = new EntityKey(spawn.CharacterId);
        return _variables is null
            ? default
            : new NameStyle(
                FixedString64.From(_variables.GetText(VariableScope.Character, spawn.CharacterId, NameStyle.TitleVariable)),
                (uint)_variables.GetCharacterNumber(character, NameStyle.ColorVariable));
    }

    private void RestoreSavedSections(ZoneState zone, EntityHandle handle, CharacterSpawnRequest spawn)
    {
        // The saved section is the truth for this character: values left from an earlier session go.
        _variables?.ClearOwner(VariableScope.Character, spawn.CharacterId);
        foreach (var section in spawn.State.Sections)
        {
            if (string.Equals(section.Name, VariableStore.CharacterSectionName, StringComparison.Ordinal))
            {
                if (_variables is not null
                    && !_variables.TryRestoreCharacterSection(new EntityKey(spawn.CharacterId), section.Data))
                {
                    _logger.LogWarning(
                        "The saved variables of character {CharacterId} could not all be read. What was read is used, the saved data is kept as it is, and changes made to variables in this session are not saved.",
                        spawn.CharacterId);
                }

                continue;
            }

            if (!zone.World.Components.TryRestoreSaved(zone.World, handle, section.Name, section.Data)
                && zone.World.Components.HasSaved(section.Name))
            {
                _logger.LogWarning(
                    "The saved section {Section} of character {CharacterId} could not be read as its component; the character starts without it and the section is kept.",
                    section.Name,
                    spawn.CharacterId);
            }
        }
    }

    private static bool TryResolvePosition(
        ZoneState zone,
        ContentSnapshot content,
        CharacterSpawnRequest spawn,
        ClassDefinition classDefinition,
        out Position position,
        out Error error)
    {
        position = spawn.Components.Position;
        error = default;

        if (MapBelongs(content, zone, position.Map))
        {
            return true;
        }

        if (!MapBelongs(content, zone, classDefinition.StartMap))
        {
            error = CharacterErrors.ContentNotReadyError(
                "The class start map is not part of the zone's pinned content revision.");
            return false;
        }

        position = new Position(
            classDefinition.StartMap,
            classDefinition.StartPosition.ToWorldCenter(),
            classDefinition.StartDirection);
        return true;
    }

    private static bool MapBelongs(ContentSnapshot content, ZoneState zone, MapId map) =>
        !map.IsEmpty
        && content.Maps.TryGet(map, out var contentMap)
        && zone.Simulates(contentMap.Definition);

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
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == radius
                        && FreeMovementKernel.Fits(walls, tile.ToWorldCenter(), CharacterBody.Box))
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

    private Result RestoreParty(CharacterSpawnRequest spawn, Tick tick)
    {
        PartyRecord? party = spawn.Party;
        if (party is null)
        {
            return Result.Ok();
        }

        if (_parties is null)
        {
            return Result.Fail(
                CharacterErrors.PartyRestoreFailedError(
                    "No world party registry is composed to restore the durable membership."));
        }

        var projected = new PartyId(ProjectPartyId(party.Id));
        if (_parties.TryGetPartyId(spawn.Key, out PartyId existing))
        {
            return existing.Equals(projected)
                ? Result.Ok()
                : Result.Fail(
                    CharacterErrors.PartyRestoreFailedError(
                        "The character already belongs to a different party in the world registry."));
        }

        var leader = new EntityKey(party.LeaderCharacterId);
        Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];
        var count = 0;

        foreach (var memberId in party.MemberCharacterIds)
        {
            if (count < members.Length)
            {
                members[count++] = new EntityKey(memberId);
            }
        }

        if (!_parties.Restore(projected, leader, members[..count]))
        {
            return Result.Fail(
                CharacterErrors.PartyRestoreFailedError(
                    "The world party registry refused the restored roster."));
        }

        for (var index = 0; index < count; index++)
        {
            if (!members[index].Equals(spawn.Key))
            {
                _ = _parties.SetOffline(members[index], tick);
            }
        }

        _ = _parties.SetOnline(spawn.Key);
        return Result.Ok();
    }

    /// <summary>Projects a durable party GUID onto a safe, deterministic 63-bit simulation identity.</summary>
    /// <param name="partyId">The durable party identity.</param>
    /// <returns>A non-zero projection stable across processes and restarts.</returns>
    /// <remarks>
    /// The projection deliberately clears the top bit so the simulation registry's monotonic allocation
    /// counter cannot approach <see cref="ulong.MaxValue"/> because of a restored identity.
    /// </remarks>
    private static ulong ProjectPartyId(Guid partyId)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        const ulong safeMask = 0x7FFF_FFFF_FFFF_FFFFUL;

        Span<byte> bytes = stackalloc byte[16];
        _ = partyId.TryWriteBytes(bytes);

        var hash = offsetBasis;
        for (var index = 0; index < bytes.Length; index++)
        {
            hash = (hash ^ bytes[index]) * prime;
        }

        hash &= safeMask;
        return hash == 0 ? 1UL : hash;
    }
}
