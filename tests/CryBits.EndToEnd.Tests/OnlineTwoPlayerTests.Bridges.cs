using CryBits.Client.Events;
using CryBits.Client.Session;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Math;
using CryBits.Rendering.Views;
using System.Text.Json.Nodes;

namespace CryBits.EndToEnd.Tests;

public sealed partial class OnlineTwoPlayerTests
{
    /// <summary>
    /// The footbridge of the village: one player climbs onto it, another walks under, their swings do not
    /// reach each other, and the height is kept over a relog and a restart.
    /// </summary>
    [Fact]
    public async Task One_walks_over_the_bridge_and_one_under_and_melee_does_not_reach()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DirectoryInfo folder = Directory.CreateTempSubdirectory("crybits-bridge-");
        var onDeck = new TilePosition(24, 16);
        try
        {
            BuildStarterGameWithRecipe(
                folder.FullName,
                """{ "recipes": [] }""",
                source =>
                {
                    Change(Path.Combine(source, "maps", "village.json"), map => map["fightRule"] = "free");
                    Change(Path.Combine(source, "rules.json"), rules => rules["fairPlay"]!["protectionSeconds"] = 0);
                });

            await using (var server = await Server.StartAsync(folder, ct))
            {
                await using (LiveClientSession above = server.Client())
                await using (LiveClientSession below = server.Client())
                {
                    await JoinAsync(above, "above_player", "Alice", ct);
                    await JoinAsync(below, "below_player", "Bruna", ct);

                    // East along row 16 is the west stairs, then the deck.
                    await WalkToAsync(above, onDeck, ct);
                    Assert.Equal(1, Self(above).Position.Floor);

                    // Round the stairs to the south, then north under the deck to the same spot.
                    await WalkToAsync(below, new TilePosition(21, 18), ct);
                    await WalkToAsync(below, new TilePosition(24, 18), ct);
                    await WalkToAsync(below, onDeck, ct);
                    Assert.Equal(0, Self(below).Position.Floor);
                    await WaitUntilAsync(() => Sees(above, below) && Sees(below, above), () => above.Pump() + below.Pump(), ct);

                    ReplicaEntity alice = Other(below, above);
                    Assert.Equal(1, alice.Position.Floor);
                    var health = alice.Vitals.Hp;
                    ClientEventReader heard = below.Runtime.Events.Subscribe();
                    await below.Commands.AttackAsync(alice.Key, ct);
                    ClientEvent refused = await NextAsync<CommandRejectedRaised>(below, heard, ct);
                    Assert.Equal((int)CommandRejectionReason.NotVisible, refused.Detail);
                    Assert.Equal(health, Other(below, above).Vitals.Hp);
                    AssertOk(await above.DisconnectAsync(ct));
                    AssertOk(await below.DisconnectAsync(ct));
                }
            }

            await using var restarted = await Server.StartAsync(folder, ct);
            await using LiveClientSession last = restarted.Client();
            await LogInAndSelectAsync(last, "above_player", ct);
            await WaitUntilAsync(() => Sees(last, last), last.Pump, ct);
            Assert.Equal((onDeck, 1), (Self(last).Position.Tile, Self(last).Position.Floor));
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        static void Change(string path, Action<JsonNode> change)
        {
            var node = JsonNode.Parse(File.ReadAllText(path))!;
            change(node);
            File.WriteAllText(path, node.ToJsonString());
        }

        static ReplicaEntity Other(LiveClientSession seen, LiveClientSession who) =>
            seen.Runtime.Synchronizer.World.TryGet(who.LocalPlayer.Key, out ReplicaEntity? entity)
                ? entity!
                : throw new InvalidOperationException("The other player is not in view.");
    }
}
