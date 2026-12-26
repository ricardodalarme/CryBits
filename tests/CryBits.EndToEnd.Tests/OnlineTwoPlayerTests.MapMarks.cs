using CryBits.Gameplay.Shared.Maps;
using CryBits.Client.Events;
using CryBits.Client.Session;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using CryBits.Networking.Messages;

namespace CryBits.EndToEnd.Tests;

public sealed partial class OnlineTwoPlayerTests
{
    [Fact]
    public async Task Party_members_and_friendly_characters_are_marked_and_monsters_are_not()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        // Without fog, so the shop across the village is marked from where players appear.
        DirectoryInfo folder = BuildGameWithCaveDoorInTheVillage(villageFog: false);
        await using var server = await Server.StartAsync(folder, ct);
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
        await first.Commands.PartyInviteAsync(second.LocalPlayer.Key, ct);
        await WaitUntilAsync(
            () => secondHeard.TryRead(out ClientEvent invited) && invited.Kind == ClientEventKind.Party,
            () => second.Pump(),
            ct);
        await second.Commands.PartyAcceptAsync(first.LocalPlayer.Key, ct);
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

    [Fact]
    public async Task Marks_of_a_map_left_behind_do_not_come_back_with_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DirectoryInfo folder = BuildGameWithCaveDoorInTheVillage();
        try
        {
            await using var server = await Server.StartAsync(folder, ct);
            await using LiveClientSession alice = server.Client();
            await using LiveClientSession bruno = server.Client();
            ClientEventReader heard = alice.Runtime.Events.Subscribe();
            ClientEvent latest = default;
            int Pump()
            {
                var read = alice.Pump() + bruno.Pump();
                while (heard.TryRead(out ClientEvent raised))
                {
                    if (raised.Kind == ClientEventKind.MapMarks)
                    {
                        latest = raised;
                    }
                }

                return read;
            }

            await JoinAsync(alice, "alice_account", "Alice", ct);
            await JoinAsync(bruno, "bruno_account", "Bruno", ct);
            await WaitUntilAsync(() => Sees(alice, bruno) && Sees(bruno, alice), Pump, ct);
            await alice.Commands.PartyInviteAsync(bruno.LocalPlayer.Key, ct);
            await Task.Delay(200, ct);
            Pump();
            await bruno.Commands.PartyAcceptAsync(alice.LocalPlayer.Key, ct);
            await Task.Delay(200, ct);
            Pump();

            // The cave has no one to mark but the party.
            await WalkIntoCaveAsync(alice, Pump, ct);
            await WalkIntoCaveAsync(bruno, Pump, ct);
            await WaitUntilAsync(
                () => latest.Map == CaveMap && latest.Marks.Any(static mark => mark.Kind == MapMarkKind.Party),
                Pump,
                ct);
            Guid shared = alice.Replication.Zone;

            // Leaving the party sends both outside, where there is nothing to mark either.
            await alice.Commands.PartyLeaveAsync(ct);
            await WaitUntilAsync(() => latest.Map == WildsMap && latest.Marks.IsEmpty, Pump, ct);

            // Back through the door, into a copy of the same cave that is hers alone.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            WorldPosition door = new TilePosition(30, 4).ToWorldCenter();
            while (alice.Runtime.Synchronizer.World.CurrentMap == WildsMap)
            {
                if (alice.Runtime.Synchronizer.World.TryGet(alice.LocalPlayer.Key, out ReplicaEntity? self))
                {
                    await StepAsync(alice, door with { Y = self.Position.World.Y - 1024 }, deadline.Token);
                }

                await Task.Delay(33, deadline.Token);
                Pump();
            }

            await WaitUntilAsync(() => latest.Map == CaveMap && latest.Marks.IsEmpty, Pump, deadline.Token);
            Assert.NotEqual(shared, alice.Replication.Zone);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_note_is_told_only_to_who_wrote_it_and_is_still_there_after_a_restart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DirectoryInfo folder = BuildGameWithCaveDoorInTheVillage();
        try
        {
            WorldPosition at = default;
            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using LiveClientSession alice = server.Client();
                await using LiveClientSession bruno = server.Client();
                var mine = new MarkListener(alice);
                var his = new MarkListener(bruno);
                int Pump() => mine.Pump() + his.Pump();
                await JoinAsync(alice, "alice_account", "Alice", ct);
                await JoinAsync(bruno, "bruno_account", "Bruno", ct);
                await WaitUntilAsync(() => Sees(alice, bruno) && Sees(bruno, alice), Pump, ct);

                at = Self(alice).Position.World;
                Guid village = alice.Runtime.Synchronizer.World.CurrentMap.Value;

                // A note for a map she is not on is refused.
                AssertOk(await alice.Commands.SendModuleCommandAsync(
                    new SetMapNote(WildsMap.Value, at.X, at.Y, "Elsewhere", Remove: false), ct));
                AssertOk(await alice.Commands.SendModuleCommandAsync(
                    new SetMapNote(village, at.X, at.Y, "Good\nherbs", Remove: false), ct));
                await WaitUntilAsync(() => mine.Note is "Goodherbs", Pump, ct);
                Assert.Null(his.Note);
            }

            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using LiveClientSession alice = server.Client();
                var mine = new MarkListener(alice);
                await ReturnAsync(alice, "alice_account", ct);
                await WaitUntilAsync(() => mine.Note is "Goodherbs", mine.Pump, ct);

                AssertOk(await alice.Commands.SendModuleCommandAsync(
                    new SetMapNote(mine.Latest.Map.Value, at.X, at.Y, string.Empty, Remove: true), ct));
                await WaitUntilAsync(() => mine.Note is null, mine.Pump, ct);

                // The refused note was never written.
                await EnterWildsAsync(alice, mine.Latest.Map, ct);
                await WaitUntilAsync(() => mine.Latest.Map == WildsMap, mine.Pump, ct);
                Assert.Null(mine.Note);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Ground_is_under_fog_until_walked_and_stays_explored_after_a_restart()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DirectoryInfo folder = BuildGameWithCaveDoorInTheVillage();
        try
        {
            int cellX;
            int cellY;
            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using LiveClientSession alice = server.Client();
                var mine = new FogListener(alice);
                await JoinAsync(alice, "alice_account", "Alice", ct);
                await WaitUntilAsync(() => mine.Cells.Count > 0, mine.Pump, ct);
                TilePosition tile = Self(alice).Position.World.ToTile();
                cellX = ExploredCells.CellOf(tile.X);
                cellY = ExploredCells.CellOf(tile.Y);
                Assert.True(mine.Seen(cellX, cellY));
                Assert.False(mine.Seen(cellX + 8, cellY));
            }

            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using LiveClientSession alice = server.Client();
                var mine = new FogListener(alice);
                await ReturnAsync(alice, "alice_account", ct);
                await WaitUntilAsync(() => mine.Seen(cellX, cellY), mine.Pump, ct);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private sealed class FogListener(LiveClientSession client)
    {
        private readonly ClientEventReader _heard = client.Runtime.Events.Subscribe();

        public Dictionary<(int X, int Y), string> Cells { get; } = [];

        public bool Seen(int cellX, int cellY) =>
            Cells.TryGetValue((ExploredCells.ChunkOf(cellX), ExploredCells.ChunkOf(cellY)), out var chunk)
            && ExploredCells.IsSet(chunk, ExploredCells.IndexOf(cellX, cellY));

        public int Pump()
        {
            var read = client.Pump();
            while (_heard.TryRead(out ClientEvent raised))
            {
                if (raised.Kind == ClientEventKind.MapExplored)
                {
                    foreach (ExploredChunk chunk in raised.Chunks)
                    {
                        Cells[(chunk.X, chunk.Y)] = chunk.Cells;
                    }
                }
            }

            return read;
        }
    }

    private sealed class MarkListener(LiveClientSession client)
    {
        private readonly ClientEventReader _heard = client.Runtime.Events.Subscribe();

        public ClientEvent Latest { get; private set; }

        public string? Note => Latest.Marks.IsDefault
            ? null
            : Latest.Marks.Where(static mark => mark.Kind == MapMarkKind.Note).Select(static mark => mark.Text).FirstOrDefault();

        public int Pump()
        {
            var read = client.Pump();
            while (_heard.TryRead(out ClientEvent raised))
            {
                if (raised.Kind == ClientEventKind.MapMarks)
                {
                    Latest = raised;
                }
            }

            return read;
        }
    }
}
