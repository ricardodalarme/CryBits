using CryBits.Client.Chat;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Gameplay.Shared.Cutscenes;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace CryBits.Client.Cutscenes;

/// <summary>
/// The player's side of watching a cutscene: it takes the keyboard so nothing else happens, and skips. The
/// game shows the <c>Cutscene</c> screen file while it is open.
/// </summary>
public sealed class CutsceneWindow(ScreenContext context) : ClientWindow(context)
{
    private CutsceneDefinition? Scene =>
        Context.Self is { } self
        && self.TryGet(out CutsceneWatch watch)
        && watch.IsWatching
        && Context.Content.Definitions.Get<CutsceneDefinition>().TryGet(watch.Cutscene, out var scene)
            ? scene
            : null;

    /// <summary>Who speaks in the scene now, set as it plays.</summary>
    public string Speaker { get; set; } = string.Empty;

    /// <summary>What is being said, set as it plays.</summary>
    public string Line { get; set; } = string.Empty;

    private string Hint()
    {
        if (Context.Self is { } self && self.TryGet(out CutsceneWatch watch) && watch.Voters > 1)
        {
            return string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                Context.Texts.Local("ui.cutscene.votes", "{0} of {1} want to skip. Press Escape or Enter to agree."),
                watch.Votes,
                watch.Voters
            );
        }

        return Context.Texts.Local("ui.cutscene.hint", "Press Escape or Enter to skip.");
    }

    /// <summary>Whether a scene is playing. It ends only when the server says so.</summary>
    public override bool IsOpen
    {
        get => Scene is not null;
        set { }
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        if (Scene is not { } scene)
        {
            return false;
        }

        // Not the keys a fight hammers, or a scene would be gone before it was seen.
        if (
            !scene.Unskippable
            && (
                keys.Pressed(Keys.Escape)
                || keys.Pressed(Keys.Enter)
                || keys.PadPressed(Buttons.Start)
                || keys.PadPressed(Buttons.B)
            )
        )
        {
            Skip();
        }

        return true;
    }

    private void Skip() =>
        _ = Context.Requests.Run(async () =>
        {
            var result = await new CutsceneSender(Context.Session.Commands).SkipCutsceneAsync();
            if (!result.Succeeded)
            {
                Context.State<ChatLog>().Add(result.Error!);
            }
        });

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Values["cutscene.hint"] = Hint;
        bindings.Values["cutscene.speaker"] = () => Speaker;
        bindings.Values["cutscene.line"] = () => Line;
        bindings.Flags["cutscene.talking"] = () => Line.Length > 0;
        bindings.Values["cutscene.skip"] = () => Context.Texts.Local("ui.cutscene.skip", "Skip");
        bindings.Flags["cutscene.can_skip"] = () => Scene is { Unskippable: false };
        bindings.Actions["rpg.cutscene_skip"] = Skip;
    }
}
