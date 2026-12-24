using CryBits.Client;
using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Shared;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Hud;

/// <summary>Verifies client-side combat state tracking, logout refusal with countdown, and fair-play refusal copy.</summary>
public sealed class FightScreensTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly EntityKey Monster = new(Guid.Parse("33333333-3333-4333-8333-333333333333"));

    [Fact]
    public void Damage_puts_player_in_combat_and_blocks_logout_until_cleared()
    {
        var dir = Directory.CreateTempSubdirectory("crybits-fight-");
        try
        {
            var store = new ClientOptionsStore(Path.Combine(dir.FullName, "user-options.txt"));
            var player = new ClientUiLocalPlayer { Key = Local, Name = "Alice" };
            var world = new ReplicaWorld();
            var runtime = new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty));
            var screens = new ScreenList(
                HostTestKit.Session(HostTestKit.OnlineOptions()),
                runtime,
                world,
                player,
                () => ClientContentFixture.ItemSnapshot(),
                store);

            Assert.False(screens.Get<CombatState>().InCombat);
            Assert.Equal(0, screens.Get<CombatState>().SecondsLeft);
            Assert.False(screens.Bindings.Flags["player.in_combat"]());
            Assert.Equal(string.Empty, screens.Bindings.Values["player.combat_seconds"]());

            // Taking damage puts the local player in combat.
            runtime.Publish(ClientEvent.Damage(10, Monster, Local, 12, critical: false));
            screens.Update();

            Assert.True(screens.Get<CombatState>().InCombat);
            Assert.True(screens.Get<CombatState>().SecondsLeft > 0);
            Assert.True(screens.Bindings.Flags["player.in_combat"]());
            Assert.Contains("In combat", screens.Bindings.Values["player.combat_seconds"](), StringComparison.Ordinal);

            // Attempting to log out while in combat is refused with a countdown message.
            screens.Bindings.Actions["client.logout"]();
            Assert.Contains("before logging out", screens.Bindings.Values["chat.log"](), StringComparison.Ordinal);
            Assert.Contains("before logging out", screens.Bindings.Values["game.notice"](), StringComparison.Ordinal);

            // Dying clears combat state.
            runtime.Publish(ClientEvent.EntityDied(20, Local, Monster));
            screens.Update();

            Assert.False(screens.Get<CombatState>().InCombat);
            Assert.Equal(0, screens.Get<CombatState>().SecondsLeft);
        }
        finally
        {
            try
            {
                dir.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void Fair_play_refusal_reasons_have_player_facing_messages()
    {
        Assert.Equal("Players cannot fight here.", Refusals.Refusal(CommandRejectionReason.SafeArea));
        Assert.Equal("That player is protected right now.", Refusals.Refusal(CommandRejectionReason.TargetProtected));
        Assert.Equal("You cannot hurt your own party.", Refusals.Refusal(CommandRejectionReason.SameParty));
        Assert.Equal("Not while you are in combat.", Refusals.Refusal(CommandRejectionReason.InCombat));
        Assert.Equal("That is not yours yet.", Refusals.Refusal(CommandRejectionReason.NotYourLoot));
    }
}
