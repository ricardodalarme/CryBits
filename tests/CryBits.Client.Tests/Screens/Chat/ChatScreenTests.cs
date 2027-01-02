using CryBits.Client.Bank;
using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Hud;
using CryBits.Core.Ids;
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
        screens.Context.State<ChatLog>().Tab = ChatTab.Private;

        screens.Get<HudWindow>().Say("my secret");

        Assert.Contains(
            "Write to someone first",
            screens.Context.State<ChatLog>().Text().Replace('\n', ' '),
            StringComparison.Ordinal
        );
        Assert.Empty(screens.State<ChatMemory>().Partner);

        // The partner stays the one written to, even when a third player writes.
        screens.State<ChatMemory>().Partner = "Friend";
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
        Assert.Contains(
            "(Short sword)",
            screens.Context.State<ChatLog>().Text().Replace('\n', ' '),
            StringComparison.Ordinal
        );
        screens.Get<HudWindow>().Say("my secret");

        var sent = ModuleFrames.ReadCommand<SendChat>((await fixture.SingleSentAsync<SendChat>()).Payload);
        Assert.Equal(new SendChat(ChatChannel.Private, "my secret", "Friend"), sent);
        Assert.Equal("Carl", screens.State<ChatMemory>().LastWhisperer);
    }

    [Fact]
    public async Task The_next_character_starts_with_an_empty_chat_memory()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        screens.State<ChatMemory>().LastWhisperer = "Friend";
        screens.State<ChatMemory>().Partner = "Friend";
        screens.Get<HudWindow>().Say("/g hello");
        var before = screens.State<ChatMemory>();

        screens.Bindings.Actions["client.logout"]();
        await fixture.PumpUntilAsync(() => screens.State<ChatMemory>() != before, "the game was never started over");

        Assert.Empty(screens.State<ChatMemory>().LastWhisperer);
        Assert.Empty(screens.State<ChatMemory>().Partner);
    }

    [Fact]
    public async Task Bound_names_use_the_new_world_states_after_the_world_states_are_replaced()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var screens = fixture.Screens;
        var before = screens.State<ChatLog>();
        screens.Bindings.Actions["client.logout"]();
        await fixture.PumpUntilAsync(() => screens.State<ChatLog>() != before, "the game was never started over");

        fixture.Runtime.Publish(SystemMessageRaised.Create(0, EntityKey.Empty, "The door is locked."));
        screens.Update();

        Assert.Contains("The door is locked.", screens.Bindings.Values["chat.log"](), StringComparison.Ordinal);

        screens.Bindings.Actions["rpg.bank_amount"]();
        Assert.NotEqual(0, screens.State<BankState>().Step);
    }
}
