using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions;

// The commands about the character: look, name colour and quests.
public sealed partial class EventEditorForm
{
    private ImmutableArray<ContentId<LookDefinition>> _looks = [];
    private ImmutableArray<ContentId<QuestDefinition>> _quests = [];

    /// <summary>The looks a command can give, with the class that offers each.</summary>
    public IReadOnlyList<string> LookChoices { get; private set; } = [];

    /// <summary>Whether the selected line gives a look.</summary>
    public bool HasLook => Line is { IsHeader: false, Command: LookCommand };

    /// <summary>The look given.</summary>
    public int LookIndex
    {
        get => Line?.Command is LookCommand look ? _looks.IndexOf(look.Look) : -1;
        set
        {
            if (!_loading && HasLook && (uint)value < (uint)_looks.Length && value != LookIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new LookCommand(_looks[value]), []);
            }
        }
    }

    /// <summary>The quests a command can give or finish.</summary>
    public IReadOnlyList<string> QuestChoices { get; private set; } = [];

    /// <summary>Whether the selected line gives or finishes a quest.</summary>
    public bool HasQuest => Line is { IsHeader: false, Command: QuestCommand };

    /// <summary>The quest.</summary>
    public int QuestIndex
    {
        get => Line?.Command is QuestCommand quest ? _quests.IndexOf(quest.Quest) : -1;
        set
        {
            if (
                !_loading
                && HasQuest
                && (uint)value < (uint)_quests.Length
                && value != QuestIndex
                && Line is { Command: QuestCommand quest } line
            )
            {
                Replace(line.Block, line.Index, quest with { Quest = _quests[value] }, []);
            }
        }
    }

    /// <summary>Whether the selected line colours the name.</summary>
    public bool HasColor => Line is { IsHeader: false, Command: NameColorCommand };

    /// <summary>The colour as <c>#RRGGBB</c>, or empty for the usual one.</summary>
    public string NameColor
    {
        get => Line?.Command is NameColorCommand { Color: { } color } ? NameColors.Format(color) : string.Empty;
        set
        {
            if (_loading || !HasColor || value is null || Line is not { } line)
            {
                return;
            }

            LookTint? color = null;
            if (!string.IsNullOrWhiteSpace(value))
            {
                if (!NameColors.TryParse(value, out var parsed))
                {
                    return;
                }

                color = parsed;
            }

            var next = new NameColorCommand(color);
            if (!next.Equals(line.Command))
            {
                Replace(line.Block, line.Index, next, []);
            }
        }
    }

    private void ReadCharacterChoices()
    {
        var looks = (_draft?.Definitions.Classes.Items ?? [])
            .SelectMany(owner => owner.Looks.Select(look => (look.Id, Name: $"{Read(owner.Name)}: {Read(look.Name)}")))
            .OrderBy(static look => look.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _looks = [.. looks.Select(static look => look.Id)];
        LookChoices = [.. looks.Select(static look => look.Name)];

        var quests = (_draft?.Definitions.Quests.Items ?? [])
            .Select(quest => (quest.Id, Name: Read(quest.Name)))
            .OrderBy(static quest => quest.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _quests = [.. quests.Select(static quest => quest.Id)];
        QuestChoices = [.. quests.Select(static quest => quest.Name)];
    }

    private string LookName(ContentId<LookDefinition> look) =>
        _looks.IndexOf(look) is var at && at >= 0 ? LookChoices[at] : "a missing look";

    private string QuestName(ContentId<QuestDefinition> quest) =>
        _quests.IndexOf(quest) is var at && at >= 0 ? QuestChoices[at] : "a missing quest";
}
