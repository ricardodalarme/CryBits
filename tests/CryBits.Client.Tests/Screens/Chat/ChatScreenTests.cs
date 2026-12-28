using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Screens.Hud;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Testing;

namespace CryBits.Client.Tests.Screens.Chat;

public sealed class ChatScreenTests
{
    [Fact]
    public async Task The_private_tab_never_says_anything_aloud()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        screens.Context.Log.Tab = ChatTab.Private;

        screens.Get<HudWindow>().Say("my secret");

        Assert.Contains(
            "Write to someone first",
            screens.Context.Log.Text().Replace('\n', ' '),
            StringComparison.Ordinal
        );
        Assert.Empty(screens.Game.Chat.Partner);

        // The partner stays the one written to, even when a third player writes.
        screens.Game.Chat.Partner = "Friend";
        fixture.Runtime.Publish(
            new ChatRaised
            {
                ServerTick = 101,
                Subject = SocialScreenFixture.Other,
                Channel = ChatChannel.Private,
                Message = "see my <Short sword> <3",
                FromName = "Carl",
                ToName = "Hero",
            }
        );
        screens.Update();
        // A typed name in angle brackets does not pass for a link.
        Assert.Contains("(Short sword)", screens.Context.Log.Text().Replace('\n', ' '), StringComparison.Ordinal);
        screens.Get<HudWindow>().Say("my secret");

        var sent = ModuleFrames.ReadCommand<SendChat>((await fixture.SingleSentAsync<SendChat>()).Payload);
        Assert.Equal(new SendChat(ChatChannel.Private, "my secret", "Friend"), sent);
        Assert.Equal("Carl", screens.Game.Chat.LastWhisperer);
    }

    [Fact]
    public async Task The_next_character_starts_with_an_empty_chat_memory()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        screens.Game.Chat.LastWhisperer = "Friend";
        screens.Game.Chat.Partner = "Friend";
        screens.Get<HudWindow>().Say("/g hello");
        var before = screens.Game.Chat;

        screens.Bindings.Actions["client.logout"]();
        await fixture.PumpUntilAsync(() => screens.Game.Chat != before, "the game was never started over");

        Assert.Empty(screens.Game.Chat.LastWhisperer);
        Assert.Empty(screens.Game.Chat.Partner);
    }
}
