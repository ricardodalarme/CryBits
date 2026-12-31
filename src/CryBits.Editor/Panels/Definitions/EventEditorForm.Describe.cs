using System.Text.RegularExpressions;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    private string Describe(EventLine line)
    {
        var indent = new string(' ', line.Depth * 4);
        if (line.IsHeader)
        {
            return indent
                + (
                    line.Command is ChoicesCommand question
                        ? $"Answer \"{Read(question.Choices[line.Block[^1].Branch].Text)}\""
                    : line.Command is RepeatCommand ? "Each time"
                    : line.Block[^1].Branch == 0 ? "Then"
                    : "Else"
                );
        }

        return indent
            + line.Command switch
            {
                SayCommand say => $"Say \"{Read(say.Text)}\"",
                ChoicesCommand question => $"Ask \"{Read(question.Text)}\"",
                EffectsCommand effects => Sentence(effects.Effects.Select(Plain), "Do nothing"),
                IfCommand branch => "If "
                    + Sentence(branch.Conditions.Select(static condition => condition.Describe()), "always"),
                RepeatCommand => "Repeat",
                CallCommand call => "Run "
                    + (
                        _shared.IndexOf(call.Event) is var known && known >= 0
                            ? SharedChoices[known]
                            : "a missing event"
                    ),
                BreakCommand => "Stop repeating",
                WaitCommand wait => FormattableString.Invariant(
                    $"Wait {wait.Ticks / (double)TickRate.DefaultHertz:0.###} s"
                ),
                NoticeCommand notice => $"Notice \"{Read(notice.Text)}\"",
                SoundCommand played => "Play "
                    + (_sounds.IndexOf(played.Sound) is var at && at >= 0 ? SoundChoices[at] : "a missing sound"),
                MusicCommand music => "Music: "
                    + (
                        music.Music.IsEmpty ? MapMusic
                        : _tracks.IndexOf(music.Music) is var track && track >= 0 ? MusicChoices[track + 1]
                        : "a missing track"
                    ),
                VisualCommand visual => "Show effect "
                    + (
                        _visuals.IndexOf(visual.Visual) is var effect && effect >= 0
                            ? VisualChoices[effect]
                            : "(missing)"
                    )
                    + " on "
                    + (visual.AtEvent ? "this event" : Cast(visual.Npc)),
                SpawnNpcCommand spawn => FormattableString.Invariant(
                    $"Spawn up to {spawn.Count} {NpcName(spawn.Npc)} here"
                ),
                RemoveNpcCommand remove => $"Remove spawned {NpcName(remove.Npc)}",
                HideNpcCommand hide => (hide.Hidden ? "Hide " : "Show ")
                    + NpcName(hide.Npc)
                    + (hide.Hidden ? " from this player" : " to this player again"),
                LookCommand look => "Change look to " + LookName(look.Look),
                TitleCommand title => title.Title.IsEmpty
                    ? "Take the title away"
                    : $"Set title \"{Read(title.Title)}\"",
                NameColorCommand name => "Name colour "
                    + (name.Color is { } tint ? NameColors.Format(tint) : "as usual"),
                QuestCommand quest => (quest.Finish ? "Finish quest " : "Give quest ") + QuestName(quest.Quest),
                CutsceneCommand scene => "Cutscene "
                    + (_scenes.IndexOf(scene.Cutscene) is var shown && shown >= 0 ? SceneChoices[shown] : "(missing)"),
                BankCommand bank => "Open bank "
                    + (_banks.IndexOf(bank.Bank) is var vault && vault >= 0 ? BankChoices[vault] : "(missing)"),
                CraftingCommand craft => "Open crafting "
                    + (
                        _stations.IndexOf(craft.Station) is var place && place >= 0
                            ? StationChoices[place]
                            : "(missing)"
                    ),
                ShopCommand shop => "Open shop "
                    + (_shops.IndexOf(shop.Shop) is var found && found >= 0 ? ShopChoices[found] : "(missing)"),
                WalkCommand walk => FormattableString.Invariant(
                    $"Walk {Cast(walk.Npc)} {walk.Tiles} tiles {walk.Direction}"
                ),
                FaceCommand face => $"Turn {Cast(face.Npc)} "
                    + (face.Direction == Direction.None ? "towards the other" : face.Direction.ToString()),
                EndCommand => "End",
                var added when _vocabulary.TryGetName(added.GetType(), out var name) => DescribeCustom(name, added),
                var added => added.ToString(),
            };
    }

    private static string DescribeCustom(string name, EventCommand command)
    {
        var fields = RuleFields.Describe(command.GetType());
        if (fields.IsEmpty)
        {
            return name;
        }

        var parts = fields.Select(field =>
            FormattableString.Invariant($"{field.Path}={RecordAccess.GetPath(command, field.Path)}")
        );
        return $"{name}: {string.Join(", ", parts)}";
    }

    private string Cast(ContentId<NpcDefinition> npc) =>
        npc.IsEmpty ? "the player"
        : _npcs.IndexOf(npc) is var at && at >= 0 ? WhoChoices[at + 1]
        : "a missing NPC";

    private static string Plain(Effect effect) =>
        effect switch
        {
            GiveItemEffect give => FormattableString.Invariant($"Give {give.Amount} {give.Item.Value:D}"),
            TakeItemEffect take => FormattableString.Invariant($"Take {take.Amount} {take.Item.Value:D}"),
            SetVariableEffect set => string.IsNullOrWhiteSpace(set.AmountFormula)
                ? FormattableString.Invariant($"{set.Operation} {set.Key} {set.Value}")
                : FormattableString.Invariant($"{set.Operation} {set.Key} ({set.AmountFormula})"),
            DamageEffect damage => FormattableString.Invariant($"Damage {damage.Amount}"),
            HealEffect heal => FormattableString.Invariant($"Heal {heal.Amount}"),
            FullRestoreEffect => "Full restore",
            GiveExperienceEffect experience => FormattableString.Invariant($"Give {experience.Amount} experience"),
            ChangeClassEffect change => $"Change class to {change.ClassId.Value:D}",
            PlayVisualEffect visual => $"Show effect {visual.Visual.Value:D}",
            WarpEffect warp => FormattableString.Invariant($"Teleport to {warp.Position.X},{warp.Position.Y}"),
            SetRespawnEffect respawn => FormattableString.Invariant(
                $"Set respawn to {respawn.Position.X},{respawn.Position.Y}"
            ),
            _ => effect.Type,
        };

    // Descriptions name things by identity; a maker knows them by name.
    private string Sentence(IEnumerable<string> parts, string none)
    {
        var sentence = string.Join("; ", parts);
        return sentence.Length == 0 ? none : Identity().Replace(sentence, match => NameOf(Guid.Parse(match.Value)));
    }

    private string NameOf(Guid id)
    {
        if (_draft is null)
        {
            return id.ToString("D");
        }

        var definitions = _draft.Definitions;
        var name = definitions.Items.Items.FirstOrDefault(item => item.Id.Value == id)?.Name
            ?? definitions.Classes.Items.FirstOrDefault(item => item.Id.Value == id)?.Name
            ?? definitions.VisualEffects.Items.FirstOrDefault(item => item.Id.Value == id)?.Name;
        return name is { } key ? Read(key) : id.ToString("D")[..8];
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex Identity();
}
