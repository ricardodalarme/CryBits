using CryBits.Client.Screens;
using CryBits.Client.Events;
using CryBits.Client.Interface;
using CryBits.Client.Screens.Shared;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;

namespace CryBits.Client.Progression;

/// <summary>
/// The player's class, level and experience on the HUD and in the character window, and what is said
/// when a level is reached.
/// </summary>
public sealed class CharacterGrowth(ScreenContext context) : ScreenPart(context)
{
    private ClassSummary Summary => new(Context.Content, Context.Texts.Local, Context.Texts.Text);

    private ClassDefinition? OwnClass =>
        Context.Self?.Profile is { } profile && Context.Content.Definitions.Classes.TryGet(profile.Class, out var found)
            ? found
            : null;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        ScreenTexts texts = Context.Texts;
        bindings.Values["character.summary"] = Text;
        bindings.Values["player.experience"] = () => Context.Self?.Progression is { } p
            ? texts.Format("ui.hud.experience", "Experience {0}/{1}", p.Experience, ExperienceFor(p.Level + 1))
            : texts.Local("ui.hud.experience_label", "Experience");
        bindings.Percents["player.experience_percent"] = () =>
        {
            if (Context.Self?.Progression is not { } p)
            {
                return 0;
            }

            long from = ExperienceFor(p.Level);
            long span = ExperienceFor(p.Level + 1) - from;
            return span <= 0 ? 0 : Math.Clamp(100.0 * (p.Experience - from) / span, 0, 100);
        };
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised.Kind != ClientEventKind.LevelUp || raised.Subject != Context.Player.Key)
        {
            return;
        }

        Context.Player.Level = raised.Amount;
        Context.Log.Add(Context.Texts.Format("ui.chat.level_up", "You reached level {0}!", raised.Amount));
        var notice = Context.Texts.Format("ui.notice.level_up", "Level {0}!", raised.Amount);
        var gained = OwnClass is { } own ? Summary.Gained(own, raised.Amount) : string.Empty;
        if (gained.Length > 0)
        {
            Context.Log.Add(gained);
            notice += "\n" + gained;
        }

        Context.Log.Announce(notice);
    }

    private long ExperienceFor(int level) => Summary.ExperienceFor(OwnClass, level);

    // Class, level, experience with numbers, what a level adds and the next reward.
    private string Text()
    {
        if (Context.Self?.Progression is not { } progression || OwnClass is not { } own)
        {
            return string.Empty;
        }

        ScreenTexts texts = Context.Texts;
        ProgressionRules rules = Context.Content.Rules.Progression;
        long next = ExperienceFor(progression.Level + 1);
        string[] lines =
        [
            texts.Format("ui.character.class_level", "{0}, level {1}", texts.Text(own.Name), progression.Level),
            progression.Level >= rules.MaxLevel
                ? texts.Local("ui.character.max_level", "Highest level reached.")
                : texts.Format(
                    "ui.character.experience",
                    "Experience {0}/{1} ({2} to go)",
                    progression.Experience,
                    next,
                    Math.Max(0, next - progression.Experience)),
            Summary.Growth(own),
            Summary.NextReward(own, progression.Level),
        ];
        return string.Join('\n', lines.Where(static line => line.Length > 0));
    }
}
