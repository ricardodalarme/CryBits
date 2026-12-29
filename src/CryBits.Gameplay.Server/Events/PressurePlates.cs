using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Events;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Events;

/// <summary>
/// Keeps the world switches a pressure plate holds while somebody stands on it, and releases them when the
/// last player leaves by any way, a disconnect included.
/// </summary>
internal sealed class PressurePlates
{
    private readonly VariableStore _variables;
    private readonly ZoneCopy? _copy;
    private readonly Dictionary<Guid, ImmutableArray<string>> _held = [];
    private readonly Dictionary<Guid, ImmutableArray<string>> _plateSwitches = [];
    private readonly HashSet<MapId> _looked = [];
    private readonly List<Guid> _released = [];

    internal PressurePlates(VariableStore variables, ZoneCopy? copy)
    {
        _variables = variables;
        _copy = copy;
    }

    internal void Reset()
    {
        _held.Clear();
        _plateSwitches.Clear();
        _looked.Clear();
    }

    // A plate holds world switches while stood on: an earlier Enter page sets them to non-zero, and a later
    // Leave page conditioned on those switches sets the same switches back to zero without delay.
    internal ImmutableArray<string> PlateSwitches(ContentSnapshot content, EventPlacement placement)
    {
        if (_plateSwitches.TryGetValue(placement.Key, out var cached))
        {
            return cached;
        }

        var bound = ImmutableArray<string>.Empty;
        if (
            content.Definitions.Events.TryGet(placement.Event, out var definition)
            && TryGetRawPlateSwitches(definition, out var rawKeys)
        )
        {
            var builder = ImmutableArray.CreateBuilder<string>(rawKeys.Length);
            foreach (var raw in rawKeys)
            {
                var key = EventSelf.Key(raw, placement.Key);
                if (!builder.Contains(key, StringComparer.Ordinal))
                {
                    builder.Add(key);
                }
            }

            bound = builder.ToImmutable();
        }

        _plateSwitches[placement.Key] = bound;
        return bound;
    }

    internal void Hold(Guid placement, ImmutableArray<string> switches)
    {
        if (!_held.ContainsKey(placement))
        {
            _held[placement] = switches;
            if (_copy is null)
            {
                _ = _variables.SetNumber(VariableScope.World, Guid.Empty, HoldKey(placement), 1);
            }
        }
    }

    internal bool AnySwitchActive(ImmutableArray<string> switches)
    {
        foreach (var key in switches)
        {
            if (_variables.GetNumber(VariableScope.World, Guid.Empty, key) != 0)
            {
                return true;
            }
        }

        return false;
    }

    // Who is on a plate is looked at, not remembered from their steps, so that leaving by disconnect, warp
    // or death releases it too. A shared map is also looked at once when its first player arrives, which
    // releases a plate that was held when the server or the zone stopped without touching levers.
    internal void Release(in SystemContext context, IReadOnlyDictionary<EntityKey, EventSession> sessions)
    {
        if (_copy is null)
        {
            foreach (var actor in context.World.Query<EventViews>())
            {
                if (
                    !context.World.Has<Position>(actor)
                    || !context.Content.Maps.TryGet(context.World.Read<Position>(actor).Map, out var content)
                    || !_looked.Add(content.Definition.Id)
                )
                {
                    continue;
                }

                foreach (var placement in content.Definition.Events)
                {
                    var switches = PlateSwitches(context.Content, placement);
                    if (switches.IsEmpty)
                    {
                        continue;
                    }

                    if (IsStoodOn(sessions, placement.Key))
                    {
                        Hold(placement.Key, switches);
                    }
                    else if (ShouldRecoverStuckPlate(context.Content, placement.Key, switches))
                    {
                        _held[placement.Key] = switches;
                    }
                }
            }
        }

        if (_held.Count == 0)
        {
            return;
        }

        _released.Clear();
        foreach (var (placement, _) in _held)
        {
            if (!IsStoodOn(sessions, placement))
            {
                _released.Add(placement);
            }
        }

        foreach (var placement in _released)
        {
            var switches = _held[placement];
            _held.Remove(placement);
            if (_copy is null)
            {
                _ = _variables.SetNumber(VariableScope.World, Guid.Empty, HoldKey(placement), 0);
            }

            foreach (var key in switches)
            {
                if (!IsHeldByAnotherPlate(context.Content, sessions, placement, key))
                {
                    _ = _variables.SetNumber(VariableScope.World, Guid.Empty, key, 0);
                }
            }
        }
    }

    private static bool TryGetRawPlateSwitches(EventDefinition definition, out ImmutableArray<string> keys)
    {
        keys = [];
        for (var index = 1; index < definition.Pages.Length; index++)
        {
            var page = definition.Pages[index];
            if (
                page.Trigger != EventTrigger.Leave
                || page.Commands.IsDefaultOrEmpty
                || page.Conditions.IsDefaultOrEmpty
                || !OnlyPlainWorldSets(page, zero: true)
            )
            {
                continue;
            }

            var conditionsMatch = true;
            foreach (var condition in page.Conditions)
            {
                if (
                    condition is not VariableCondition { Scope: VariableScope.World, OtherKey: null } check
                    || !IsActiveSwitchCheck(check)
                    || !WritesPlainWorldSet(page, check.Key, zero: true)
                )
                {
                    conditionsMatch = false;
                    break;
                }
            }

            if (!conditionsMatch)
            {
                continue;
            }

            var rawBuilder = ImmutableArray.CreateBuilder<string>();
            foreach (var command in page.Commands)
            {
                foreach (var effect in ((EffectsCommand)command).Effects)
                {
                    var key = ((SetVariableEffect)effect).Key;
                    if (!rawBuilder.Contains(key, StringComparer.Ordinal))
                    {
                        rawBuilder.Add(key);
                    }
                }
            }

            if (rawBuilder.Count == 0 || !EarlierEnterSetsAll(definition, index, page.Conditions, rawBuilder))
            {
                continue;
            }

            keys = rawBuilder.ToImmutable();
            return true;
        }

        return false;
    }

    private static bool OnlyPlainWorldSets(EventPage page, bool zero)
    {
        foreach (var command in page.Commands)
        {
            if (command is not EffectsCommand { Effects.IsDefaultOrEmpty: false } effects)
            {
                return false;
            }

            foreach (var effect in effects.Effects)
            {
                if (
                    effect
                        is not SetVariableEffect
                        {
                            Scope: VariableScope.World,
                            Operation: VariableOperation.Set,
                            AmountFormula: null,
                            DelayTicks: 0,
                            RepeatCount: 0,
                            ChancePercent: 100,
                            Target: EffectTarget.Target,
                            Conditions.IsDefaultOrEmpty: true,
                        } set
                    || (zero ? set.Value != 0 : set.Value == 0)
                )
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool WritesPlainWorldSet(EventPage page, string key, bool zero)
    {
        foreach (var command in page.Commands)
        {
            if (command is not EffectsCommand effects)
            {
                continue;
            }

            foreach (var effect in effects.Effects)
            {
                if (
                    effect
                        is SetVariableEffect
                        {
                            Scope: VariableScope.World,
                            Operation: VariableOperation.Set,
                            AmountFormula: null,
                            DelayTicks: 0,
                            RepeatCount: 0,
                            ChancePercent: 100,
                            Target: EffectTarget.Target,
                            Conditions.IsDefaultOrEmpty: true,
                        } set
                    && set.Key == key
                    && (zero ? set.Value == 0 : set.Value != 0)
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsActiveSwitchCheck(VariableCondition check) =>
        check.Operator switch
        {
            ComparisonOperator.Equal => check.Value != 0,
            ComparisonOperator.NotEqual => check.Value == 0,
            ComparisonOperator.Greater => check.Value >= 0,
            ComparisonOperator.GreaterOrEqual => check.Value >= 1,
            _ => false,
        };

    private static bool EarlierEnterSetsAll(
        EventDefinition definition,
        int beforeIndex,
        ImmutableArray<Condition> conditions,
        ImmutableArray<string>.Builder keys
    )
    {
        for (var earlier = 0; earlier < beforeIndex; earlier++)
        {
            var enter = definition.Pages[earlier];
            if (enter.Trigger != EventTrigger.Enter)
            {
                continue;
            }

            var all = true;
            foreach (var key in keys)
            {
                if (!TryReadPlainWorldSet(enter, key, out var written) || written == 0)
                {
                    all = false;
                    break;
                }

                foreach (var condition in conditions)
                {
                    if (
                        condition is VariableCondition check
                        && string.Equals(check.Key, key, StringComparison.Ordinal)
                        && check.Operator == ComparisonOperator.Equal
                        && written != check.Value
                    )
                    {
                        all = false;
                        break;
                    }
                }

                if (!all)
                {
                    break;
                }
            }

            if (all)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryReadPlainWorldSet(EventPage page, string key, out long value)
    {
        foreach (var command in page.Commands)
        {
            if (command is not EffectsCommand effects)
            {
                continue;
            }

            foreach (var effect in effects.Effects)
            {
                if (
                    effect
                        is SetVariableEffect
                        {
                            Scope: VariableScope.World,
                            Operation: VariableOperation.Set,
                            AmountFormula: null,
                            DelayTicks: 0,
                            RepeatCount: 0,
                            ChancePercent: 100,
                            Target: EffectTarget.Target,
                            Conditions.IsDefaultOrEmpty: true,
                        } set
                    && string.Equals(set.Key, key, StringComparison.Ordinal)
                )
                {
                    value = set.Value;
                    return true;
                }
            }
        }

        value = 0;
        return false;
    }

    private static string HoldKey(Guid placement) =>
        string.Create(CultureInfo.InvariantCulture, $"e.{placement:N}.__held");

    private bool IsHeldByAnotherPlate(
        ContentSnapshot content,
        IReadOnlyDictionary<EntityKey, EventSession> sessions,
        Guid releasingPlacement,
        string boundKey
    )
    {
        foreach (var (otherPlacement, otherSwitches) in _held)
        {
            if (
                otherPlacement != releasingPlacement
                && IsStoodOn(sessions, otherPlacement)
                && ContainsOrdinal(otherSwitches, boundKey)
            )
            {
                return true;
            }
        }

        if (_copy is not null)
        {
            return false;
        }

        foreach (var map in content.Maps.Items)
        {
            if (!map.Definition.Copy.IsShared)
            {
                continue;
            }

            foreach (var other in map.Definition.Events)
            {
                if (
                    other.Key != releasingPlacement
                    && ContainsOrdinal(PlateSwitches(content, other), boundKey)
                    && _variables.GetNumber(VariableScope.World, Guid.Empty, HoldKey(other.Key)) != 0
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool ShouldRecoverStuckPlate(ContentSnapshot content, Guid placement, ImmutableArray<string> switches)
    {
        if (_variables.GetNumber(VariableScope.World, Guid.Empty, HoldKey(placement)) != 0)
        {
            return true;
        }

        foreach (var key in switches)
        {
            if (
                _variables.GetNumber(VariableScope.World, Guid.Empty, key) != 0
                && !NonPlateWritesWorldKey(content, key)
            )
            {
                return true;
            }
        }

        return false;
    }

    private bool NonPlateWritesWorldKey(ContentSnapshot content, string boundKey)
    {
        foreach (var map in content.Maps.Items)
        {
            foreach (var placement in map.Definition.Events)
            {
                if (
                    !PlateSwitches(content, placement).IsEmpty
                    || !content.Definitions.Events.TryGet(placement.Event, out var definition)
                )
                {
                    continue;
                }

                if (EventWritesWorldKey(definition, placement.Key, boundKey))
                {
                    return true;
                }
            }
        }

        foreach (var definition in content.Definitions.Events.Items)
        {
            if (TryGetRawPlateSwitches(definition, out _))
            {
                continue;
            }

            if (EventWritesWorldKey(definition, definition.Id.Value, boundKey))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EventWritesWorldKey(EventDefinition definition, Guid placement, string boundKey)
    {
        foreach (var page in definition.Pages)
        {
            if (CommandsWriteWorldKey(page.Commands, placement, boundKey))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CommandsWriteWorldKey(ImmutableArray<EventCommand> commands, Guid placement, string boundKey)
    {
        if (commands.IsDefaultOrEmpty)
        {
            return false;
        }

        foreach (var command in commands)
        {
            switch (command)
            {
                case EffectsCommand effects:
                    foreach (var effect in effects.Effects)
                    {
                        if (
                            effect is SetVariableEffect { Scope: VariableScope.World } set
                            && string.Equals(EventSelf.Key(set.Key, placement), boundKey, StringComparison.Ordinal)
                        )
                        {
                            return true;
                        }
                    }

                    break;
                case IfCommand branch:
                    if (
                        CommandsWriteWorldKey(branch.Then, placement, boundKey)
                        || CommandsWriteWorldKey(branch.Else, placement, boundKey)
                    )
                    {
                        return true;
                    }

                    break;
                case ChoicesCommand question:
                    foreach (var choice in question.Choices)
                    {
                        if (CommandsWriteWorldKey(choice.Commands, placement, boundKey))
                        {
                            return true;
                        }
                    }

                    break;
                case RepeatCommand loop:
                    if (CommandsWriteWorldKey(loop.Commands, placement, boundKey))
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }

    private static bool ContainsOrdinal(ImmutableArray<string> values, string target)
    {
        foreach (var value in values)
        {
            if (string.Equals(value, target, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsStoodOn(IReadOnlyDictionary<EntityKey, EventSession> sessions, Guid placement)
    {
        foreach (var session in sessions.Values)
        {
            if (session.Standing.Contains(placement))
            {
                return true;
            }
        }

        return false;
    }
}
