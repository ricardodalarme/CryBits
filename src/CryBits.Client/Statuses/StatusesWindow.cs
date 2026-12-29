using System.Globalization;
using System.Text;
using CryBits.Client.Combat;
using CryBits.Client.Interface;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Statuses;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Statuses;

namespace CryBits.Client.Statuses;

/// <summary>
/// The status icons of the player and of the target: remaining time, stacks, tooltips, and click to
/// cancel on the player's own.
/// </summary>
public sealed class StatusesWindow(ScreenContext context) : ClientWindow(context)
{
    private PlayerTarget Target => Context.State<PlayerTarget>();

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Lists["player.statuses"] = () => StatusSlotsFor(Context.Self, isSelf: true);
        bindings.Flags["player.statuses_visible"] = () => HasVisibleStatuses(Context.Self);
        bindings.Lists["target.statuses"] = () => StatusSlotsFor(Target.Entity, isSelf: false);
        bindings.Flags["target.statuses_visible"] = () => Target.Entity is { } target && HasVisibleStatuses(target);
    }

    private static bool HasVisibleStatuses(ReplicaEntity? entity) =>
        entity is not null && !entity.ActiveStatuses.IsEmpty;

    private List<ListEntry> StatusSlotsFor(ReplicaEntity? entity, bool isSelf)
    {
        if (entity is null || entity.ActiveStatuses.IsEmpty)
        {
            return [];
        }

        var entries = entity.ActiveStatuses;
        var ordered = new List<(StatusInstance Entry, StatusDefinition Def)>(entries.Length);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (Context.Content.Definitions.Statuses.TryGet(entry.StatusId, out var def))
            {
                ordered.Add((entry, def));
            }
        }

        if (ordered.Count == 0)
        {
            return [];
        }

        // Own effects first, then Positive, then Negative, then Neutral, then name order.
        var selfKey = Context.Player.Key;
        ordered.Sort(
            (a, b) =>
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
            }
        );

        var currentTick = (long)Context.World.LastServerTick;
        var rows = new List<ListEntry>(ordered.Count);
        foreach (var (entry, def) in ordered)
        {
            var statusId = entry.StatusId;
            var canCancel = isSelf && def.Polarity == StatusPolarity.Positive;
            var seconds = StatusText.RemainingSeconds(entry.ExpiresAtTick, currentTick, Context.Session.Link.TickRate);
            var badge = FormatStatusBadge(entry.Stacks, seconds);
            var tooltip = FormatStatusTooltip(def, entry, seconds, canCancel);
            var accent = def.Tint ?? StatusAccent(def.Polarity);
            AssetId? icon = def.Icon.IsEmpty ? null : def.Icon;

            rows.Add(
                new ListEntry(
                    Context.Texts.Text(def.Name),
                    canCancel
                        ? () =>
                            Context.Requests.Send(() =>
                                new StatusSender(Context.Session.Commands).CancelStatusAsync(statusId)
                            )
                        : static () => { },
                    Slot: new ItemSlot(icon, badge, tooltip, Accent: accent)
                )
            );
        }

        return rows;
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

        return seconds > 0 ? string.Create(CultureInfo.InvariantCulture, $"{seconds}s") : string.Empty;
    }

    private string FormatStatusTooltip(StatusDefinition def, StatusInstance entry, int seconds, bool canCancel)
    {
        var sb = new StringBuilder();
        sb.Append(Context.Texts.Text(def.Name));
        if (entry.Stacks > 1)
        {
            sb.Append(string.Create(CultureInfo.InvariantCulture, $" (x{entry.Stacks})"));
        }

        if (def.Description is { } descKey)
        {
            var desc = Context.Texts.Text(descKey);
            if (!string.IsNullOrWhiteSpace(desc))
            {
                sb.AppendLine();
                sb.Append(desc);
            }
        }

        if (entry.ShieldRemaining > 0)
        {
            sb.AppendLine();
            sb.Append(Context.Texts.Format("ui.status.shield", "Shield: {0}", entry.ShieldRemaining));
        }

        if (seconds > 0)
        {
            sb.AppendLine();
            sb.Append(Context.Texts.Format("ui.status.remaining", "{0}s remaining", seconds));
        }

        if (canCancel)
        {
            sb.AppendLine();
            sb.Append(Context.Texts.Local("ui.status.cancel_hint", "Click to cancel"));
        }

        return sb.ToString();
    }

    private static LookTint StatusAccent(StatusPolarity polarity) =>
        polarity switch
        {
            StatusPolarity.Positive => new LookTint(80, 210, 110, 255),
            StatusPolarity.Negative => new LookTint(220, 75, 75, 255),
            _ => new LookTint(110, 175, 240, 255),
        };
}
