using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions;

public sealed partial class EventEditorForm
{
    private void Show()
    {
        _loading = true;
        try
        {
            if (Definition is not null)
            {
                _page = Math.Clamp(_page, 0, Definition.Pages.Length - 1);
            }

            var others = (_draft?.Definitions.Events.Items ?? [])
                .Where(other => other.Id != Definition?.Id)
                .Select(other => (other.Id, Name: Read(other.Name)))
                .OrderBy(static other => other.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _shared = [.. others.Select(static other => other.Id)];
            SharedChoices = [.. others.Select(static other => other.Name)];
            ReadAboutChoices();
            _lines = Page is { } page ? EventCommandTree.Lines(page.Commands) : [];
            ShowLines();
            _line = Math.Min(_line, _lines.Length - 1);
            RebuildCustomFields();
            ShowRules();
            OnPropertyChanged(string.Empty);
            RemovePageCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _loading = false;
        }
    }

    // Rows are changed in place: replacing the list on leaving a text box would swallow the click that left it.
    private void ShowLines()
    {
        while (Lines.Count > _lines.Length)
        {
            Lines.RemoveAt(Lines.Count - 1);
        }

        for (var index = 0; index < _lines.Length; index++)
        {
            if (index == Lines.Count)
            {
                Lines.Add(new EventLineRow());
            }

            Lines[index].Text = Describe(_lines[index]);
        }
    }

    private void RaiseLine()
    {
        _loading = true;
        try
        {
            RebuildCustomFields();
            ShowRules();
            foreach (
                var property in new[]
                {
                    nameof(LineIndex),
                    nameof(HasText),
                    nameof(Text),
                    nameof(HasTicks),
                    nameof(Ticks),
                    nameof(HasEffects),
                    nameof(Effects),
                    nameof(HasConditions),
                    nameof(Conditions),
                    nameof(HasSound),
                    nameof(SoundIndex),
                    nameof(HasCall),
                    nameof(CallIndex),
                    nameof(CanAddChoice),
                    nameof(HasShop),
                    nameof(ShopIndex),
                    nameof(HasBank),
                    nameof(BankIndex),
                    nameof(HasStation),
                    nameof(StationIndex),
                    nameof(HasScene),
                    nameof(SceneIndex),
                    nameof(SceneEveryTime),
                    nameof(HasWho),
                    nameof(WayChoices),
                    nameof(WhoIndex),
                    nameof(WayIndex),
                    nameof(HasTiles),
                    nameof(Tiles),
                    nameof(HasMusic),
                    nameof(MusicIndex),
                    nameof(HasVisual),
                    nameof(VisualIndex),
                    nameof(PlaceIndex),
                    nameof(HasNpc),
                    nameof(NpcIndex),
                    nameof(HasCount),
                    nameof(Count),
                    nameof(HasLook),
                    nameof(LookIndex),
                    nameof(HasQuest),
                    nameof(QuestIndex),
                    nameof(HasColor),
                    nameof(NameColor),
                    nameof(HasCustomFields),
                }
            )
            {
                OnPropertyChanged(property);
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private bool Stage(EventDefinition next, List<WorkspaceEdit> edits)
    {
        if (
            _session is null
            || Definition is null
            || (!IsNew && edits.Count == 0 && ContentEquality.AreEqual(Definition, next))
        )
        {
            return false;
        }

        if (next.Name.IsEmpty)
        {
            next = next with { Name = Write(next.Name, "New event", "name", edits) };
        }

        edits.Add(
            IsNew
                ? new AddDefinitionEdit<EventDefinition>(next)
                : new UpdateDefinitionEdit<EventDefinition>(next.Id, next)
        );

        var previous = Definition;
        var wasNew = IsNew;
        Definition = next;
        IsNew = false;
        _loading = true;
        try
        {
            _session.ApplyAll([.. edits]);
            if (_session.TryGetDraftSnapshot(out var snapshot))
            {
                UpdateDraft(snapshot);
            }
        }
        catch (ArgumentException)
        {
            Definition = previous;
            IsNew = wasNew;
            return false;
        }
        finally
        {
            _loading = false;
        }

        Show();
        EditStaged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private string Read(LocalizationKey key) => _draft is null ? key.Value : GameText.Read(_draft.Localization, key);

    // A key used in two places of this event gets its own, or editing one line would change both.
    private LocalizationKey Write(LocalizationKey current, string value, string suffix, List<WorkspaceEdit> edits)
    {
        var text = _draft?.Localization ?? LocalizationSet.Empty;
        if (!current.IsEmpty && Definition is not null && Uses(current) > 1)
        {
            current = default;
        }

        var (key, edit) = GameText.Write(text, current, value, "event", suffix);
        if (current.IsEmpty)
        {
            // Two lines added in one step must not land on the same new key.
            var taken = edits.OfType<SetLocalizationEdit>().Select(static e => e.Key).ToHashSet();
            var stem = key.Value[..^(suffix.Length + 1)];
            for (var number = 2; taken.Contains(key); number++)
            {
                key = new LocalizationKey(FormattableString.Invariant($"{stem}-{number}.{suffix}"));
                edit = new SetLocalizationEdit(text.FallbackLocale, key, value.Trim());
            }
        }

        if (edit is not null)
        {
            edits.Add(edit);
        }

        return key;
    }

    private int Uses(LocalizationKey key) =>
        Definition!.Pages.Sum(page =>
            EventCommandTree
                .Lines(page.Commands)
                .Sum(line =>
                    line switch
                    {
                        { IsHeader: true, Command: ChoicesCommand question } => question
                            .Choices[line.Block[^1].Branch]
                            .Text == key
                            ? 1
                            : 0,
                        { IsHeader: true } => 0,
                        { Command: SayCommand say } => say.Text == key ? 1 : 0,
                        { Command: NoticeCommand notice } => notice.Text == key ? 1 : 0,
                        { Command: TitleCommand title } => title.Title == key ? 1 : 0,
                        { Command: ChoicesCommand question } => question.Text == key ? 1 : 0,
                        _ => 0,
                    }
                )
        );
}
