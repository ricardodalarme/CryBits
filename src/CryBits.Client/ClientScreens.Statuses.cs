using System.Globalization;
using System.Text;
using CryBits.Client.Interface;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client;

/// <summary>
/// Active status icons, remaining time, stacks, tooltips, and click-to-cancel bindings
/// for the local player HUD, target frame, and party roster.
/// </summary>
public sealed partial class ClientScreens
{
    private const long TicksPerSecond = 20;

    private void BindStatuses(InterfaceBindings bindings)
    {
        bindings.Lists["player.statuses"] = () => StatusSlotsFor(Player, isSelf: true);
        bindings.Flags["player.statuses_visible"] = () => HasVisibleStatuses(Player);
        bindings.Lists["target.statuses"] = () => StatusSlotsFor(CurrentTarget(), isSelf: false);
        bindings.Flags["target.statuses_visible"] = () => CurrentTarget() is { } target && HasVisibleStatuses(target);
    }

    private bool HasVisibleStatuses(ReplicaEntity? entity) =>
        entity is not null && !entity.ActiveStatuses.IsEmpty;

    private IReadOnlyList<ListEntry> StatusSlotsFor(ReplicaEntity? entity, bool isSelf)
    {
        if (entity is null || entity.ActiveStatuses.IsEmpty)
        {
            return [];
        }

        var entries = entity.ActiveStatuses.Entries;
        var ordered = new List<(ActiveStatusView Entry, StatusDefinition Def)>(entries.Length);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (Content.Definitions.Statuses.TryGet(entry.StatusId, out var def))
            {
                ordered.Add((entry, def));
            }
        }

        if (ordered.Count == 0)
        {
            return [];
        }

        // Own effects first, then Positive, then Negative, then Neutral, then name order.
        var selfKey = _player.Key;
        ordered.Sort((a, b) =>
        {
            var aOwn = a.Entry.Caster == selfKey ? 0 : 1;
            var bOwn = b.Entry.Caster == selfKey ? 0 : 1;
            var cmp = aOwn.CompareTo(bOwn);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = a.Def.Polarity.CompareTo(b.Def.Polarity);
            if (cmp != 0)
            {
                return cmp;
            }

            return string.Compare(a.Def.Key, b.Def.Key, StringComparison.Ordinal);
        });

        var currentTick = (long)_world.LastServerTick;
        var rows = new List<ListEntry>(ordered.Count);
        foreach (var (entry, def) in ordered)
        {
            var statusId = entry.StatusId;
            var canCancel = isSelf && def.Polarity == StatusPolarity.Positive;
            var seconds = RemainingSeconds(entry.ExpiresAtTick, currentTick);
            var badge = FormatStatusBadge(entry.Stacks, seconds);
            var tooltip = FormatStatusTooltip(def, entry, seconds, canCancel);
            var accent = def.Tint ?? StatusAccent(def.Polarity);
            AssetId? icon = def.Icon.IsEmpty ? null : def.Icon;

            rows.Add(new ListEntry(
                Text(def.Name),
                canCancel
                    ? () => Send(() => _session.CancelStatusAsync(statusId))
                    : static () => { },
                Slot: new ItemSlot(icon, badge, tooltip, Accent: accent)));
        }

        return rows;
    }

    private string FormatPartyStatuses(EntityKey memberKey)
    {
        if (!_world.TryGet(memberKey, out var entity) || entity.ActiveStatuses.IsEmpty)
        {
            return string.Empty;
        }

        var currentTick = (long)_world.LastServerTick;
        var sb = new StringBuilder();
        var count = 0;
        foreach (var entry in entity.ActiveStatuses.Entries)
        {
            if (!Content.Definitions.Statuses.TryGet(entry.StatusId, out var def))
            {
                continue;
            }

            if (count > 0)
            {
                sb.Append(", ");
            }

            sb.Append(Text(def.Name));
            if (entry.Stacks > 1)
            {
                sb.Append('x');
                sb.Append(entry.Stacks.ToString(CultureInfo.InvariantCulture));
            }

            var seconds = RemainingSeconds(entry.ExpiresAtTick, currentTick);
            if (seconds > 0)
            {
                sb.Append(' ');
                sb.Append(seconds.ToString(CultureInfo.InvariantCulture));
                sb.Append('s');
            }

            count++;
            if (count >= 4)
            {
                break;
            }
        }

        return count > 0 ? $"  [{sb}]" : string.Empty;
    }

    private static int RemainingSeconds(long expiresAtTick, long currentTick)
    {
        if (expiresAtTick <= 0)
        {
            return 0;
        }

        var remaining = expiresAtTick - currentTick;
        if (remaining <= 0)
        {
            return 1;
        }

        return (int)((remaining + TicksPerSecond - 1) / TicksPerSecond);
    }

    private static string FormatStatusBadge(byte stacks, int seconds)
    {
        if (stacks > 1 && seconds > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"x{stacks} {seconds}s");
        }

        if (stacks > 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"x{stacks}");
        }

        return seconds > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds}s")
            : string.Empty;
    }

    private string FormatStatusTooltip(StatusDefinition def, ActiveStatusView entry, int seconds, bool canCancel)
    {
        var sb = new StringBuilder();
        sb.Append(Text(def.Name));
        if (entry.Stacks > 1)
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $" (x{entry.Stacks})"));
        }

        if (def.Description is { } descKey)
        {
            var desc = Text(descKey);
            if (!string.IsNullOrWhiteSpace(desc))
            {
                sb.AppendLine();
                sb.Append(desc);
            }
        }

        if (entry.ShieldRemaining > 0)
        {
            sb.AppendLine();
            sb.Append(Format("ui.status.shield", "Shield: {0}", entry.ShieldRemaining));
        }

        if (seconds > 0)
        {
            sb.AppendLine();
            sb.Append(Format("ui.status.remaining", "{0}s remaining", seconds));
        }

        if (canCancel)
        {
            sb.AppendLine();
            sb.Append(Local("ui.status.cancel_hint", "Click to cancel"));
        }

        return sb.ToString();
    }

    private static LookTint StatusAccent(StatusPolarity polarity) => polarity switch
    {
        StatusPolarity.Positive => new LookTint(80, 210, 110, 255),
        StatusPolarity.Negative => new LookTint(220, 75, 75, 255),
        _ => new LookTint(110, 175, 240, 255),
    };
}
