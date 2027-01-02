using CryBits.Client.Interface;
using CryBits.Client.Screens;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Dialogues;

/// <summary>The dialogue panel. What it shows is <see cref="DialogueState"/>.</summary>
public sealed class DialogueWindow(ScreenContext context) : ClientWindow(context)
{
    private DialogueState Dialogue => Context.State<DialogueState>();

    /// <summary>Whether a conversation or a single NPC line is on screen. Setting it false ends it here.</summary>
    public override bool IsOpen
    {
        get => Dialogue.IsOpen;
        set
        {
            if (!value)
            {
                Dialogue.Close();
            }
        }
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        if (!IsOpen)
        {
            return false;
        }

        ReadKeys(keys);
        return true;
    }

    private static readonly Keys[] DialogueNumberKeys =
    [
        Keys.D1,
        Keys.D2,
        Keys.D3,
        Keys.D4,
        Keys.D5,
        Keys.D6,
        Keys.D7,
        Keys.D8,
    ];

    private static readonly Keys[] DialoguePadNumberKeys =
    [
        Keys.NumPad1,
        Keys.NumPad2,
        Keys.NumPad3,
        Keys.NumPad4,
        Keys.NumPad5,
        Keys.NumPad6,
        Keys.NumPad7,
        Keys.NumPad8,
    ];

    private void ReadKeys(ScreenKeys keys)
    {
        if (keys.Pressed(Keys.Up) || keys.Pressed(Keys.W) || keys.PadPressed(Buttons.DPadUp))
        {
            Dialogue.MoveSelection(-1);
        }

        if (keys.Pressed(Keys.Down) || keys.Pressed(Keys.S) || keys.PadPressed(Buttons.DPadDown))
        {
            Dialogue.MoveSelection(1);
        }

        for (var index = 0; index < DialogueNumberKeys.Length; index++)
        {
            if (keys.Pressed(DialogueNumberKeys[index]) || keys.Pressed(DialoguePadNumberKeys[index]))
            {
                Dialogue.ChooseOrdinal(index);
                return;
            }
        }

        if (keys.Pressed(Keys.Enter) || keys.Pressed(Keys.Space) || keys.Pressed(Keys.E) || keys.PadPressed(Buttons.A))
        {
            Dialogue.Confirm();
        }
        else if (keys.Pressed(Keys.Escape) || keys.PadPressed(Buttons.B) || keys.PadPressed(Buttons.Back))
        {
            Dialogue.Cancel();
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["hud.dialogue_leave"] = () => Context.Texts.Local("ui.hud.dialogue_leave", "Close");
        bindings.Flags["dialogue.visible"] = () => IsOpen;

        // A question of an event has to be answered, so no button pretends to leave it.
        bindings.Flags["dialogue.can_leave"] = () => !Dialogue.ShowsEvent || Dialogue.Choices.Count == 0;
        bindings.Flags["dialogue.waiting"] = () => Dialogue.Waiting;
        bindings.Values["dialogue.speaker"] = () => Dialogue.Speaker;
        bindings.Values["dialogue.text"] = () => Dialogue.Text;
        bindings.Values["dialogue.status"] = () => Dialogue.Hint;
        bindings.Lists["dialogue.choices"] = DialogueChoiceRows;
        bindings.Actions["rpg.dialogue_leave"] = () => Context.State<DialogueState>().Cancel();
    }

    private List<ListEntry> DialogueChoiceRows()
    {
        var rows = new List<ListEntry>(Dialogue.Choices.Count);
        for (var index = 0; index < Dialogue.Choices.Count; index++)
        {
            var position = index;
            var marker = index == Dialogue.Selected ? "> " : "  ";
            rows.Add(
                new ListEntry($"{marker}{index + 1}. {Dialogue.Choices[index].Text}", () =>
                    Dialogue.ChooseOrdinal(position)
                )
            );
        }

        return rows;
    }
}
