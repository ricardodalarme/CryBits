using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Statuses;

namespace CryBits.Client.Party;

/// <summary>The party window: members, nearby players, invites and leaving. What it shows is <see cref="PartyState"/>.</summary>
public sealed class PartyWindow(ScreenContext context) : ClientWindow(context)
{
    private PlayerNames Names => Context.State<PlayerNames>();

    private PartyState Party => Context.State<PartyState>();

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Party;

    /// <inheritdoc />
    public override bool ShowsNearbyPlayers => true;

    /// <summary>The list name of the party roster in the default interface.</summary>
    public const string PartyMembersList = "party.members";

    /// <summary>The list name of nearby players the player can invite or accept.</summary>
    public const string PartyNearbyList = "party.nearby";

    private List<ListEntry> PartyMemberRows()
    {
        if (Party.Members.Count == 0)
        {
            return [new ListEntry(Context.Texts.Local("ui.party.none", "No party yet."), () => { })];
        }

        var rows = new List<ListEntry>(Party.Members.Count);
        foreach (var member in Party.Members)
        {
            var key = member;
            var role =
                member == Party.Leader
                    ? Context.Texts.Local("ui.party.leader", "leader")
                    : Context.Texts.Local("ui.party.member", "member");
            var suffix = member == Context.Player.Key ? Context.Texts.Local("ui.party.you", " (you)") : string.Empty;
            string health;
            if (Party.TryGetRosterMember(member, out var rosterMember) && rosterMember.MaxHp == 0)
            {
                health = Context.Texts.Local("ui.party.offline", "offline");
            }
            else if (Party.TryGetRosterMember(member, out rosterMember))
            {
                health = string.Create(CultureInfo.InvariantCulture, $"HP {rosterMember.Hp}/{rosterMember.MaxHp}");
            }
            else if (Context.World.TryGet(member, out var entity))
            {
                Names.Remember(member);
                health = string.Create(CultureInfo.InvariantCulture, $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}");
            }
            else
            {
                health = Context.Texts.Local("ui.party.health_unknown", "HP --");
            }

            var statuses = StatusText.Summary(Context, member);
            rows.Add(
                new ListEntry(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{role}: {Names.Name(member)}{suffix}  {health}{statuses}"
                    ),
                    () =>
                    {
                        if (key != Context.Player.Key)
                        {
                            Party.Select(key);
                        }
                    }
                )
            );
        }

        return rows;
    }

    private List<ListEntry> PartyNearbyRows()
    {
        var rows = new List<ListEntry>();
        foreach (var key in Names.Nearby())
        {
            var at = key;
            Names.Remember(key);
            var marker = key == Party.Selected ? "> " : "  ";
            var health = Context.World.TryGet(key, out var entity)
                ? string.Create(CultureInfo.InvariantCulture, $"HP {entity.Vitals.Hp}/{entity.Vitals.MaxHp}")
                : Context.Texts.Local("ui.party.health_unknown", "HP --");
            rows.Add(
                new ListEntry(string.Create(CultureInfo.InvariantCulture, $"{marker}{Names.Name(key)}  {health}"), () =>
                    Party.Select(at)
                )
            );
        }

        if (rows.Count == 0)
        {
            rows.Add(new ListEntry(Context.Texts.Local("ui.party.no_nearby", "No other players nearby."), () => { }));
        }

        return rows;
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["hud.party_button"] = () => Context.Texts.Local("ui.hud.party_button", "Party (P)");
        bindings.Flags["window.party"] = () => IsOpen;
        bindings.Flags["party.waiting"] = () => Party.Waiting;
        bindings.Values["party.title"] = () => Context.Texts.Local("ui.party.title", "Party");
        bindings.Values["party.status"] = () => Party.Summary;
        bindings.Values["party.members_title"] = () => Context.Texts.Local("ui.party.members_title", "Members");
        bindings.Values["party.nearby_title"] = () => Context.Texts.Local("ui.party.nearby_title", "Nearby players");
        bindings.Lists[PartyMembersList] = PartyMemberRows;
        bindings.Lists[PartyNearbyList] = PartyNearbyRows;
        bindings.Actions["rpg.toggle_party"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_party"] = () => IsOpen = false;
        bindings.Actions["rpg.party_invite"] = () => _ = Party.InviteSelected();
        bindings.Actions["rpg.party_accept"] = () => _ = Party.AcceptSelected();
        bindings.Actions["rpg.party_leave"] = () => _ = Party.Leave();
        bindings.Actions["rpg.party_decline"] = () => _ = Party.DeclineInvite();
    }
}
