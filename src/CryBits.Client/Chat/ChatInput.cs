using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Chat;
using Gum.Forms.Controls;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Chat;

/// <summary>What the player types in the chat box: sending, earlier lines, reply and item links.</summary>
public sealed class ChatInput(ScreenContext context) : ScreenPart(context)
{
    private const int Remembered = 20;

    private ChatMemory Memory => Context.State<ChatMemory>();

    /// <summary>Whether something waits to be put in the chat box.</summary>
    public bool Pending => Memory.Pending.Length > 0;

    /// <summary>Puts a link to what lies in a bag slot in the chat box.</summary>
    /// <param name="slot">The bag slot.</param>
    public void Link(int slot)
    {
        if (
            Context.Self?.Inventory is not { } inventory
            || (uint)slot >= (uint)inventory.Slots.Length
            || inventory[slot].IsEmpty
            || !Context.Content.Definitions.Items.TryGet(inventory[slot].Item, out var item)
        )
        {
            return;
        }

        var shown = "<" + Context.Texts.Text(item.Name) + ">";
        Memory.Links.Add((shown, slot));
        Memory.Pending += shown;
    }

    /// <summary>Gives the box the keyboard.</summary>
    /// <param name="box">The chat box.</param>
    public void Open(TextBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.Text = (box.Text ?? string.Empty) + Memory.Pending;
        box.CaretIndex = box.Text.Length;
        box.IsFocused = true;
        Memory.Pending = string.Empty;
        Memory.Recall = Memory.Sent.Count;
    }

    /// <summary>Reads the keys of a focused chat box.</summary>
    /// <param name="keys">This frame's keys.</param>
    /// <param name="box">The chat box.</param>
    public void Read(ScreenKeys keys, TextBox box)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(box);
        if (keys.Pressed(Keys.Up) || keys.Pressed(Keys.Down))
        {
            var step = keys.Pressed(Keys.Up) ? -1 : 1;
            Memory.Recall = Math.Clamp(Memory.Recall + step, 0, Memory.Sent.Count);
            var earlier =
                Memory.Recall < Memory.Sent.Count ? Memory.Sent[Memory.Recall] : (Text: string.Empty, Links: []);
            box.Text = earlier.Text;
            box.CaretIndex = box.Text.Length;
            Memory.Links.Clear();
            Memory.Links.AddRange(earlier.Links);
            return;
        }

        if (!keys.Pressed(Keys.Enter) && !keys.Pressed(Keys.Escape))
        {
            return;
        }

        if (keys.Pressed(Keys.Enter) && !string.IsNullOrWhiteSpace(box.Text))
        {
            Memory.Sent.RemoveAll(sent => sent.Text == box.Text);
            Memory.Sent.Add((box.Text, [.. Memory.Links]));
            if (Memory.Sent.Count > Remembered)
            {
                Memory.Sent.RemoveAt(0);
            }

            Say(box.Text);
        }

        box.Text = string.Empty;
        box.IsFocused = false;
        Memory.Links.Clear();
    }

    /// <summary>Sends a line, with its reply and links written out.</summary>
    /// <param name="text">What was typed.</param>
    public void Say(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Trim().Equals("/filter", StringComparison.OrdinalIgnoreCase))
        {
            var unfiltered = !Context.Options.Current.UnfilteredChat;
            Context.Options.Apply(Context.Options.Current with { UnfilteredChat = unfiltered });
            Context
                .State<ChatLog>()
                .Tell(
                    unfiltered
                        ? Context.Texts.Local("ui.chat.filter_off", "Chat filter off.")
                        : Context.Texts.Local("ui.chat.filter_on", "Chat filter on.")
                );
            return;
        }

        var to = string.Empty;
        var trimmed = text.Trim();
        if (
            trimmed.StartsWith('/', StringComparison.Ordinal)
            && Context.Windows.Any(window => window.ReadChatCommand(trimmed))
        )
        {
            return;
        }

        if (
            trimmed.Equals("/r", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("/r ", StringComparison.OrdinalIgnoreCase)
        )
        {
            to = Memory.LastWhisperer;
            if (to.Length == 0)
            {
                Context
                    .State<ChatLog>()
                    .Tell(Context.Texts.Local("ui.chat.nobody_to_reply", "Nobody has written to you yet."));
                return;
            }

            text = trimmed[2..].Trim();
            if (text.Length == 0)
            {
                Context.State<ChatLog>().Tell(Context.Texts.Local("ui.chat.reply_empty", "Write your words after /r."));
                return;
            }
        }
        else if (!trimmed.StartsWith('/', StringComparison.Ordinal) && Context.State<ChatLog>().Tab == ChatTab.Private)
        {
            // What is written on the private tab is never said aloud.
            to = Memory.Partner;
            if (to.Length == 0)
            {
                Context
                    .State<ChatLog>()
                    .Tell(Context.Texts.Local("ui.chat.nobody_to_write", "Write to someone first: /w name words."));
                return;
            }
        }

        foreach (var (shown, slot) in Memory.Links)
        {
            text = text.Replace(shown, ChatText.BagLink(slot), StringComparison.Ordinal);
        }

        Context.Requests.Send(() =>
            to.Length > 0
                ? new ChatSender(Context.Session.Commands).SendWhisperAsync(to, text)
                : new ChatSender(Context.Session.Commands).SendChatAsync(text)
        );
    }
}
