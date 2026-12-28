using CryBits.Client.Interface;
using CryBits.Client.Progression;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;

namespace CryBits.Client.Menus;

/// <summary>The class and look chosen for a new character. Locked classes are not offered.</summary>
public sealed class ClassPicker(ScreenContext context) : ScreenPart(context)
{
    private int _class;
    private int _look;

    private IReadOnlyList<ClassDefinition> Classes => ClassSummary.Playable(Context.Content);

    /// <summary>The chosen class.</summary>
    public ClassDefinition? Class => Classes.ElementAtOrDefault(_class);

    /// <summary>The chosen look, or <see langword="null"/> for the default one.</summary>
    public LookDefinition? Look =>
        Class is { } chosen && _look >= 0 && _look < chosen.Looks.Length ? chosen.Looks[_look] : null;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        var texts = Context.Texts;
        bindings.Lists["client.classes"] = () =>
            [
                .. Classes.Select(
                    (c, index) =>
                        new ListEntry($"{(index == _class ? "> " : string.Empty)}{texts.Text(c.Name)}", () =>
                            Choose(index, 0)
                        )
                ),
            ];
        bindings.Lists["client.looks"] = () =>
            Class is not { Looks.Length: > 0 } chosen
                ? [new ListEntry(texts.Local("ui.characters.no_look", "Default look"), () => { })]
                :
                [
                    .. chosen.Looks.Select(
                        (look, index) =>
                            new ListEntry($"{(index == _look ? "> " : string.Empty)}{texts.Text(look.Name)}", () =>
                                Choose(_class, index)
                            )
                    ),
                ];
        bindings.Values["client.class_info"] = () =>
            Class is { } chosen
                ? new ClassSummary(Context.Content, texts.Local, texts.Text).Describe(chosen)
                : string.Empty;
    }

    private void Choose(int characterClass, int look)
    {
        _class = characterClass;
        _look = look;
        Context.Changed();
    }
}
