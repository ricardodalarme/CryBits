using CryBits.Client.Events;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;

namespace CryBits.EndToEnd.Tests;

public sealed partial class OnlineTwoPlayerTests
{
    [Fact]
    public async Task Party_members_and_friendly_characters_are_marked_and_monsters_are_not()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var server = await Server.StartAsync(ct);
        await using LiveClientSession first = server.Client();
        await using LiveClientSession second = server.Client();
        ClientEventReader firstHeard = first.Runtime.Events.Subscribe();
        ClientEventReader secondHeard = second.Runtime.Events.Subscribe();
        await JoinAsync(first, "first_player", "Alice", ct);
        await JoinAsync(second, "second_player", "Bruno", ct);
        await WaitUntilAsync(() => Sees(first, second) && Sees(second, first), () => first.Pump() + second.Pump(), ct);
        MapId village = first.Runtime.Synchronizer.World.CurrentMap;

        ClientEvent latest = default;
        int Hear(LiveClientSession client, ClientEventReader heard)
        {
            var read = client.Pump();
            while (heard.TryRead(out ClientEvent raised))
            {
                if (raised.Kind == ClientEventKind.MapMarks)
                {
                    latest = raised;
                }
            }

            return read;
        }

        await WaitUntilAsync(
            () => latest.Marks is { IsDefaultOrEmpty: false },
            () => Hear(first, firstHeard),
            ct);
        var npcs = server.Content.Definitions.Npcs;
        Assert.Equal(village, latest.Map);
        Assert.All(latest.Marks, mark =>
        {
            Assert.Equal(MapMarkKind.Character, mark.Kind);
            Assert.True(npcs.TryGet(new ContentId<NpcDefinition>(mark.Subject), out var npc));
            Assert.True(npc.IsLandmark);
        });
        Assert.Contains(latest.Marks, mark => npcs.Get(new ContentId<NpcDefinition>(mark.Subject)).Shop is not null);

        // Strangers are never marked; a party member is.
        await first.PartyInviteAsync(second.LocalPlayer.Key, ct);
        await WaitUntilAsync(
            () => secondHeard.TryRead(out ClientEvent invited) && invited.Kind == ClientEventKind.Party,
            () => second.Pump(),
            ct);
        await second.PartyAcceptAsync(first.LocalPlayer.Key, ct);
        await WaitUntilAsync(
            () => latest.Marks.Any(static mark => mark.Kind == MapMarkKind.Party),
            () => second.Pump() + Hear(first, firstHeard),
            ct);
        Assert.Equal(
            second.LocalPlayer.Key.Value,
            Assert.Single(latest.Marks, static mark => mark.Kind == MapMarkKind.Party).Subject);

        // A member who goes to another map drops off this one.
        await EnterWildsAsync(second, village, ct);
        await WaitUntilAsync(
            () => latest.Marks.All(static mark => mark.Kind != MapMarkKind.Party),
            () => second.Pump() + Hear(first, firstHeard),
            ct);

        // And the wilds, with nothing but spiders, list no one: only, if it came to that, the player's own death.
        ClientEvent wilds = default;
        await WaitUntilAsync(
            () => wilds.Marks is { IsDefault: false },
            () =>
            {
                var read = second.Pump() + first.Pump();
                while (secondHeard.TryRead(out ClientEvent raised))
                {
                    if (raised.Kind == ClientEventKind.MapMarks && raised.Map != village)
                    {
                        wilds = raised;
                    }
                }

                return read;
            },
            ct);
        Assert.All(wilds.Marks, static mark => Assert.Equal(MapMarkKind.Death, mark.Kind));
    }
}
