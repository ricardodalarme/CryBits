using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Characters;
using CryBits.Gameplay.Server.Death;
using CryBits.Gameplay.Server.Equipment;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.State;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Saving;

/// <summary>Everything a feature needs while one character enters the world.</summary>
/// <param name="Zone">The zone the character enters.</param>
/// <param name="Content">The pinned content.</param>
/// <param name="Spawn">The validated spawn request.</param>
/// <param name="Handle">The new zone-local entity handle.</param>
/// <param name="CharacterClass">The class the character enters as.</param>
/// <param name="Tick">The authoritative tick.</param>
/// <param name="Logger">The spawner's logger.</param>
public readonly record struct CharacterSpawnContext(
    ZoneState Zone,
    ContentSnapshot Content,
    CharacterSpawnRequest Spawn,
    EntityHandle Handle,
    ClassDefinition CharacterClass,
    Tick Tick,
    ILogger Logger
);

/// <summary>A feature's part of bringing one character into a zone.</summary>
public interface ICharacterSpawnHook
{
    /// <summary>Adds default components before saved sections are restored.</summary>
    /// <param name="context">The spawn context.</param>
    /// <returns>An error name when the entity could not be prepared, or <see langword="null"/>.</returns>
    string? Prepare(in CharacterSpawnContext context);

    /// <summary>Restores the feature's part after saved component sections are restored.</summary>
    /// <param name="context">The spawn context.</param>
    /// <returns>An unreadable section name, or <see langword="null"/>.</returns>
    string? Restore(in CharacterSpawnContext context);

    /// <summary>Runs after the character is indexed in the zone.</summary>
    /// <param name="context">The spawn context.</param>
    void Entered(in CharacterSpawnContext context);

    /// <summary>Runs when a player returns to a character that stayed in the world.</summary>
    /// <param name="content">The pinned content.</param>
    /// <param name="spawn">The validated spawn request.</param>
    void Returned(ContentSnapshot content, CharacterSpawnRequest spawn);
}

/// <summary>The built-in features' spawn hooks, in the order a character enters.</summary>
public static class CharacterSpawnHooks
{
    /// <summary>Builds the hooks over the world-scoped services a host provides.</summary>
    /// <param name="parties">The world-scoped party registry, or <see langword="null"/>.</param>
    /// <param name="variables">The variable store, or <see langword="null"/>.</param>
    /// <param name="characterStates">The per-character saved stores, or <see langword="null"/>.</param>
    /// <returns>The ordered hooks.</returns>
    public static IReadOnlyList<ICharacterSpawnHook> Create(
        PartyRegistry? parties = null,
        VariableStore? variables = null,
        IReadOnlyList<ICharacterSaveState>? characterStates = null
    )
    {
        var eventState = characterStates?.OfType<EventStateStore>().FirstOrDefault();
        return
        [
            new VitalsHook(),
            new LookHook(),
            new EquipmentHook(),
            new DeathHook(),
            new VariablesHook(variables),
            new CharacterStatesHook(characterStates),
            new EventsHook(eventState),
            new PartyHook(parties),
        ];
    }

    internal static void Warn(ILogger logger, string message) => logger.LogWarning("{Message}", message);

    private sealed class VitalsHook : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) =>
            context.Zone.World.Add(context.Handle, CustomVitalsRules.CreateFromContent(context.Content, saved: null))
                ? null
                : "player components";

        public string? Restore(in CharacterSpawnContext context) => null;

        public void Entered(in CharacterSpawnContext context) { }

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
    }

    private sealed class LookHook : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) =>
            context.Zone.World.Add(context.Handle, CharacterAppearance.Default(context.CharacterClass))
                ? null
                : "player components";

        public string? Restore(in CharacterSpawnContext context)
        {
            CharacterAppearance.KeepClassLook(context.Zone.World, context.Handle, context.CharacterClass);
            return null;
        }

        public void Entered(in CharacterSpawnContext context) { }

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
    }

    private sealed class EquipmentHook : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) => null;

        public string? Restore(in CharacterSpawnContext context)
        {
            var state = context.Spawn.State;
            var builtIn = new SavedEquipmentSlot[state.Equipment.Length];
            for (var index = 0; index < builtIn.Length; index++)
            {
                var slot = state.Equipment[index];
                builtIn[index] = new SavedEquipmentSlot(slot.Slot, slot.Item);
            }

            var custom = new EquipmentSaveSlot[state.CustomEquipment.Length];
            for (var index = 0; index < state.CustomEquipment.Length; index++)
            {
                var slot = state.CustomEquipment[index];
                custom[index] = new EquipmentSaveSlot(slot.SlotKey, slot.Copy, slot.Item);
            }

            var logger = context.Logger;
            var equipment = CharacterEquipment.Restore(
                context.Content,
                builtIn,
                custom,
                context.Spawn.CharacterId,
                message => Warn(logger, message)
            );
            return context.Zone.World.Add(context.Handle, equipment) ? null : "player components";
        }

        public void Entered(in CharacterSpawnContext context) { }

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
    }

    private sealed class DeathHook : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) => null;

        public string? Restore(in CharacterSpawnContext context)
        {
            var world = context.Zone.World;
            if (world.Read<VitalPools>(context.Handle).IsDead)
            {
                _ = world.Add(
                    context.Handle,
                    DeathSystem.LoadedDead(
                        context.Content,
                        context.CharacterClass,
                        world.Read<Position>(context.Handle).Map
                    )
                );
            }

            return null;
        }

        public void Entered(in CharacterSpawnContext context) { }

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
    }

    private sealed class VariablesHook(VariableStore? variables) : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) => null;

        public string? Restore(in CharacterSpawnContext context)
        {
            string? section = null;
            foreach (var saved in context.Spawn.State.Sections)
            {
                if (string.Equals(saved.Name, VariableStore.CharacterSectionName, StringComparison.Ordinal))
                {
                    section = saved.Data;
                    break;
                }
            }

            var key = new EntityKey(context.Spawn.CharacterId);
            var logger = context.Logger;
            CharacterVariables.Restore(variables, key, section, message => Warn(logger, message));
            return null;
        }

        public void Entered(in CharacterSpawnContext context) { }

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
    }

    private sealed class CharacterStatesHook(IReadOnlyList<ICharacterSaveState>? states) : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) => null;

        public string? Restore(in CharacterSpawnContext context)
        {
            if (states is null)
            {
                return null;
            }

            var key = new EntityKey(context.Spawn.CharacterId);
            foreach (var state in states)
            {
                if (state is VariableStore)
                {
                    continue;
                }

                state.ClearOwner(context.Spawn.CharacterId);
                foreach (var saved in context.Spawn.State.Sections)
                {
                    if (string.Equals(saved.Name, state.SectionName, StringComparison.Ordinal))
                    {
                        if (!state.TryRestoreCharacterSection(key, saved.Data))
                        {
                            Warn(
                                context.Logger,
                                $"Character section '{state.SectionName}' of {context.Spawn.CharacterId} could not be fully read."
                            );
                        }

                        break;
                    }
                }
            }

            return null;
        }

        public void Entered(in CharacterSpawnContext context) { }

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
    }

    private sealed class EventsHook(EventStateStore? state) : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) => null;

        public string? Restore(in CharacterSpawnContext context)
        {
            LoggedIn(in context);
            return null;
        }

        public void Entered(in CharacterSpawnContext context) { }

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn)
        {
            if (state is not null)
            {
                EventTriggers.LoggedIn(
                    state,
                    content,
                    new EntityKey(spawn.CharacterId),
                    isNew: spawn.State.PlayedTicks == 0
                );
            }
        }

        private void LoggedIn(in CharacterSpawnContext context)
        {
            if (state is not null)
            {
                EventTriggers.LoggedIn(
                    state,
                    context.Content,
                    new EntityKey(context.Spawn.CharacterId),
                    isNew: context.Spawn.State.PlayedTicks == 0
                );
            }
        }
    }

    private sealed class PartyHook(PartyRegistry? parties) : ICharacterSpawnHook
    {
        public string? Prepare(in CharacterSpawnContext context) => null;

        public string? Restore(in CharacterSpawnContext context) => null;

        public void Entered(in CharacterSpawnContext context) => _ = parties?.SetOnline(context.Spawn.Key);

        public void Returned(ContentSnapshot content, CharacterSpawnRequest spawn) { }
    }
}
