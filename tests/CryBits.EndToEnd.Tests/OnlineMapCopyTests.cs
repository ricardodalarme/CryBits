using System.Text.Json.Nodes;
using CryBits.Client;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Login;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Menus;
using CryBits.Client.Screens.Trade;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Events;
using CryBits.Contracts.Movement.Collision;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Networking.Security;
using CryBits.Networking.Udp;
using CryBits.Networking.Versioning;
using CryBits.Rendering.Views;
using CryBits.Server.Composition;
using CryBits.Server.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CryBits.EndToEnd.Tests;

/// <summary>Private copies of maps with real clients and a real server: the sample's cave is one per party.</summary>
public sealed partial class OnlineTwoPlayerTests
{
    private static readonly MapId VillageMap = new(Guid.Parse("db9435c7-ef10-5a47-90c7-5de774dbf274"));
    private static readonly MapId CaveMap = new(Guid.Parse("ec8d132b-6338-5312-8430-17c415502d7f"));
    private static readonly MapId WildsMap = new(Guid.Parse("d998084d-88e9-5e63-a13c-64f734d2b9a5"));
    private static readonly TilePosition TestDoor = new(19, 19);

    [Fact]
    public async Task Two_parties_in_one_dungeon_do_not_meet_and_a_reconnect_returns_inside()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DirectoryInfo folder = BuildGameWithCaveDoorInTheVillage();
        try
        {
            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using LiveClientSession alice = server.Client();
                await using LiveClientSession bruno = server.Client();
                await using LiveClientSession carla = server.Client();
                await JoinAsync(alice, "alice_account", "Alice", ct);
                await JoinAsync(bruno, "bruno_account", "Bruno", ct);
                await JoinAsync(carla, "carla_account", "Carla", ct);
                int Pump() => alice.Pump() + bruno.Pump() + carla.Pump();
                await WaitUntilAsync(() => Sees(alice, bruno) && Sees(bruno, alice) && Sees(carla, alice), Pump, ct);

                await alice.Commands.PartyInviteAsync(bruno.LocalPlayer.Key, ct);
                await Task.Delay(200, ct);
                Pump();
                await bruno.Commands.PartyAcceptAsync(alice.LocalPlayer.Key, ct);
                await Task.Delay(200, ct);
                Pump();
                Guid village = alice.Replication.Zone;

                await WalkIntoCaveAsync(alice, Pump, ct);
                await WalkIntoCaveAsync(bruno, Pump, ct);
                await WalkIntoCaveAsync(carla, Pump, ct);

                await WaitUntilAsync(
                    () => Sees(alice, bruno) && Sees(bruno, alice) && !Sees(carla, alice) && !Sees(alice, carla),
                    Pump,
                    ct);
                Assert.Equal(alice.Replication.Zone, bruno.Replication.Zone);
                Assert.NotEqual(alice.Replication.Zone, carla.Replication.Zone);
                Assert.NotEqual(village, alice.Replication.Zone);
                Guid copy = alice.Replication.Zone;

                // Bruno's connection goes and he comes back: still the party's copy.
                await bruno.DisposeAsync();
                await using LiveClientSession again = server.Client();
                await ReturnAsync(again, "bruno_account", ct);
                int PumpAgain() => alice.Pump() + again.Pump() + carla.Pump();
                await WaitUntilAsync(() => Sees(alice, again) && Sees(again, alice), PumpAgain, ct);
                Assert.Equal(copy, again.Replication.Zone);
                Assert.Equal(CaveMap, again.Runtime.Synchronizer.World.CurrentMap);

                // A trade is open between them when the party breaks up.
                ScreenList aliceScreens = Screens(alice);
                ScreenList brunoScreens = Screens(again);
                void Frame()
                {
                    PumpAgain();
                    aliceScreens.Update();
                    brunoScreens.Update();
                }

                Assert.True(aliceScreens.Get<TradeWindow>().InviteToTrade(again.LocalPlayer.Key));
                await WaitUntilAsync(
                    () => brunoScreens.Get<TradeWindow>().IsOpen && !aliceScreens.Get<TradeWindow>().TradeWaiting,
                    () => { Frame(); return 0; },
                    ct);

                // Leaving the party sends him out to a door of the cave. A party of one ends, so Alice goes too.
                await again.Commands.PartyLeaveAsync(ct);
                await WaitUntilAsync(
                    () => again.Runtime.Synchronizer.World.CurrentMap == WildsMap
                        && alice.Runtime.Synchronizer.World.CurrentMap == WildsMap,
                    PumpAgain,
                    ct);
                Assert.Equal(CaveMap, carla.Runtime.Synchronizer.World.CurrentMap);
                await WaitUntilAsync(
                    () => !aliceScreens.Get<TradeWindow>().IsOpen && !brunoScreens.Get<TradeWindow>().IsOpen,
                    () => { Frame(); return 0; },
                    ct);
                Assert.True(aliceScreens.Get<TradeWindow>().TradePartner.IsEmpty);
                Assert.True(brunoScreens.Get<TradeWindow>().TradePartner.IsEmpty);
            }

            // Carla was inside when the server stopped. Her copy is gone, so she returns outside the door.
            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using LiveClientSession carla = server.Client();
                await ReturnAsync(carla, "carla_account", ct);
                await WaitUntilAsync(() => !carla.LocalPlayer.Key.IsEmpty && Sees(carla, carla), carla.Pump, ct);

                Assert.Equal(WildsMap, carla.Runtime.Synchronizer.World.CurrentMap);
                Assert.Equal(new TilePosition(30, 6), Self(carla).Position.Tile);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static async Task ReturnAsync(LiveClientSession client, string account, CancellationToken ct)
    {
        // The old session may still be closing, so the first tries can find the character in use.
        AssertOk(await client.Accounts.LoginAsync(account, "password-1", ct));
        var character = Assert.Single((await client.Characters.ListCharactersAsync(ct)).Characters);
        AssertOk(await client.Characters.SelectCharacterAsync(character.Id, ct));
    }

    private static async Task WalkIntoCaveAsync(LiveClientSession client, Func<int> pump, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        await WaitUntilAsync(() => !client.LocalPlayer.Key.IsEmpty && Sees(client, client), pump, ct);
        WorldPosition door = TestDoor.ToWorldCenter();
        while (client.Runtime.Synchronizer.World.CurrentMap == VillageMap)
        {
            WorldPosition from = Self(client).Position.World;
            await StepAsync(client, door with { Y = Math.Max(door.Y, from.Y + 1024) }, deadline.Token);
            await Task.Delay(33, deadline.Token);
            pump();
        }

        Assert.Equal(CaveMap, client.Runtime.Synchronizer.World.CurrentMap);
    }

    /// <summary>A copy of the sample whose cave also has a door in the village, away from the wilds' monsters.</summary>
    private static DirectoryInfo BuildGameWithCaveDoorInTheVillage(bool villageFog = true)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CryBits.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        string sample = Path.Combine(root.FullName, "samples", "StarterGame");
        DirectoryInfo source = Directory.CreateTempSubdirectory("crybits-copies-source-");
        DirectoryInfo output = Directory.CreateTempSubdirectory("crybits-copies-");
        foreach (string file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(source.FullName, Path.GetRelativePath(sample, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        string village = Path.Combine(source.FullName, "maps", "village.json");
        JsonNode map = JsonNode.Parse(File.ReadAllText(village))!;
        map["warps"]!.AsArray().Add(new JsonObject
        {
            ["from"] = new JsonObject { ["x"] = TestDoor.X, ["y"] = TestDoor.Y },
            ["target"] = new JsonObject
            {
                ["map"] = CaveMap.Value.ToString("D"),
                ["position"] = new JsonObject { ["x"] = 19, ["y"] = 26 },
                ["facing"] = "up",
            },
        });
        if (!villageFog)
        {
            map["minimap"] = new JsonObject { ["fog"] = false };
        }

        File.WriteAllText(village, map.ToJsonString());

        ContentCompileResult result = ContentCompiler.Compile(new ContentCompileRequest(
            source.FullName,
            Path.Combine(source.FullName, "assets"),
            ContentRevision.New(),
            ContentSchemaVersion.Current,
            Strict: true,
            Path.Combine(output.FullName, GameContent.BundleName)));
        source.Delete(recursive: true);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        return output;
    }
}
