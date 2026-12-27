using System.Linq;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Progression;

/// <summary>The list of gestures: click one, or choose with the arrows or the d-pad and confirm.</summary>
public sealed class EmoteWindow(ScreenContext context) : ClientWindow(context)
{
    private int _selected;

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Modal;

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Emotes;

    private IReadOnlyList<EmoteDefinition> Known =>
        [.. Context.Content.Definitions.Emotes.All.ToArray().OrderBy(static e => e.Command, StringComparer.Ordinal)];

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => base.IsOpen;
        // A game without gestures has no list.
        set => base.IsOpen = value && Context.Content.Definitions.Emotes.All.Length > 0;
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.emotes"] = () => IsOpen;
        bindings.Flags["emotes.available"] = () => Context.Content.Definitions.Emotes.All.Length > 0;
        bindings.Values["emotes.title"] = () => Context.Texts.Local("ui.emotes.title", "Gestures");
        bindings.Values["emotes.hint"] = () => Context.Texts.Local("ui.emotes.hint", "Or type the command shown in the chat.");
        bindings.Values["hud.emotes_button"] = () => Context.Texts.Local("ui.hud.emotes_button", "Gestures (G)");
        bindings.Lists["emotes.list"] = Rows;
        bindings.Actions["rpg.toggle_emotes"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.close_emotes"] = () => IsOpen = false;
    }

    /// <inheritdoc />
    public override void ReadOpenKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var known = Known;
        if (keys.Pressed(Keys.Up) || keys.PadPressed(Buttons.DPadUp))
        {
            Move(-1, known.Count);
        }
        else if (keys.Pressed(Keys.Down) || keys.PadPressed(Buttons.DPadDown))
        {
            Move(1, known.Count);
        }
        else if ((keys.Pressed(Keys.Enter) || keys.PadPressed(Buttons.A)) && known.Count > 0)
        {
            Make(known[Math.Clamp(_selected, 0, known.Count - 1)].Id);
        }
    }

    /// <summary>Makes a gesture and closes the list, so the character is seen.</summary>
    public void Make(ContentId<EmoteDefinition> emote)
    {
        Context.Requests.Send(() => Context.Session.Commands.UseEmoteAsync(emote));
        IsOpen = false;
    }

    private void Move(int delta, int count)
    {
        if (count > 0)
        {
            _selected = (Math.Clamp(_selected, 0, count - 1) + delta + count) % count;
            Context.Changed();
        }
    }

    private IReadOnlyList<ListEntry> Rows()
    {
        var known = Known;
        var rows = new List<ListEntry>(known.Count);
        for (var index = 0; index < known.Count; index++)
        {
            var emote = known[index];
            var mark = index == Math.Clamp(_selected, 0, known.Count - 1) ? "> " : string.Empty;
            rows.Add(new ListEntry(
                $"{mark}{Context.Texts.Text(emote.Name)}  /{emote.Command}",
                () => Make(emote.Id)));
        }

        return rows;
    }
}
