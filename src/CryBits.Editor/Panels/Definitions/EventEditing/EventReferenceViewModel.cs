using CryBits.Content.Definitions.Events;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Definitions.EventEditing;

/// <summary>The words, waits and things the selected command names.</summary>
public sealed class EventReferenceViewModel : EventPartViewModel
{
    internal EventReferenceViewModel(EventDocument document)
        : base(document)
    {
        document.LineSelected += (_, _) => OnPropertyChanged(string.Empty);
    }

    /// <summary>Whether the selected line plays a sound.</summary>
    public bool HasSound => Line is { IsHeader: false, Command: SoundCommand };

    /// <summary>The sound played.</summary>
    public int SoundIndex
    {
        get => Line?.Command is SoundCommand played ? Catalogs.Sounds.IndexOf(played.Sound) : -1;
        set
        {
            if (
                !Document.Loading
                && HasSound
                && (uint)value < (uint)Catalogs.Sounds.Length
                && value != SoundIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new SoundCommand(Catalogs.Sounds[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line calls a shared event.</summary>
    public bool HasCall => Line is { IsHeader: false, Command: CallCommand };

    /// <summary>The event called.</summary>
    public int CallIndex
    {
        get => Line?.Command is CallCommand call ? Catalogs.Shared.IndexOf(call.Event) : -1;
        set
        {
            if (
                !Document.Loading
                && HasCall
                && (uint)value < (uint)Catalogs.Shared.Length
                && value != CallIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new CallCommand(Catalogs.Shared[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line opens a shop.</summary>
    public bool HasShop => Line is { IsHeader: false, Command: ShopCommand };

    /// <summary>The shop opened.</summary>
    public int ShopIndex
    {
        get => Line?.Command is ShopCommand shop ? Catalogs.Shops.IndexOf(shop.Shop) : -1;
        set
        {
            if (
                !Document.Loading
                && HasShop
                && (uint)value < (uint)Catalogs.Shops.Length
                && value != ShopIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new ShopCommand(Catalogs.Shops[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line opens a bank.</summary>
    public bool HasBank => Line is { IsHeader: false, Command: BankCommand };

    /// <summary>The bank opened.</summary>
    public int BankIndex
    {
        get => Line?.Command is BankCommand bank ? Catalogs.Banks.IndexOf(bank.Bank) : -1;
        set
        {
            if (
                !Document.Loading
                && HasBank
                && (uint)value < (uint)Catalogs.Banks.Length
                && value != BankIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new BankCommand(Catalogs.Banks[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line opens a crafting place.</summary>
    public bool HasStation => Line is { IsHeader: false, Command: CraftingCommand };

    /// <summary>The crafting place opened.</summary>
    public int StationIndex
    {
        get => Line?.Command is CraftingCommand craft ? Catalogs.Stations.IndexOf(craft.Station) : -1;
        set
        {
            if (
                !Document.Loading
                && HasStation
                && (uint)value < (uint)Catalogs.Stations.Length
                && value != StationIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new CraftingCommand(Catalogs.Stations[value]), []);
            }
        }
    }

    /// <summary>Whether the selected line plays a cutscene.</summary>
    public bool HasScene => Line is { IsHeader: false, Command: CutsceneCommand };

    /// <summary>The cutscene played.</summary>
    public int SceneIndex
    {
        get => Line?.Command is CutsceneCommand scene ? Catalogs.Scenes.IndexOf(scene.Cutscene) : -1;
        set
        {
            if (
                !Document.Loading
                && HasScene
                && (uint)value < (uint)Catalogs.Scenes.Length
                && value != SceneIndex
                && Line is { Command: CutsceneCommand played } line
            )
            {
                Replace(line.Block, line.Index, played with { Cutscene = Catalogs.Scenes[value] }, []);
            }
        }
    }

    /// <summary>Whether a character who has seen the cutscene sees it again.</summary>
    public bool SceneEveryTime
    {
        get => Line?.Command is CutsceneCommand { EveryTime: true };
        set
        {
            if (!Document.Loading && Line is { Command: CutsceneCommand played } line && value != played.EveryTime)
            {
                Replace(line.Block, line.Index, played with { EveryTime = value }, []);
            }
        }
    }

    /// <summary>Whether the selected line has words to type.</summary>
    public bool HasText =>
        Choice is not null
        || Line is { IsHeader: false, Command: SayCommand or NoticeCommand or ChoicesCommand or TitleCommand };

    /// <summary>The words of the selected line.</summary>
    public string Text
    {
        get =>
            Choice is { } choice
                ? Read(choice.Text)
                : Line?.Command switch
                {
                    SayCommand say => Read(say.Text),
                    NoticeCommand notice => Read(notice.Text),
                    ChoicesCommand question => Read(question.Text),
                    TitleCommand title => title.Title.IsEmpty ? string.Empty : Read(title.Title),
                    _ => string.Empty,
                };
        set
        {
            if (Document.Loading || !HasText || value is null || value == Text || Line is not { } line)
            {
                return;
            }

            // Only a title may be emptied: that takes it away.
            if (string.IsNullOrWhiteSpace(value))
            {
                if (Choice is null && line.Command is TitleCommand { Title.IsEmpty: false })
                {
                    Replace(line.Block, line.Index, new TitleCommand(default), []);
                }

                return;
            }

            var edits = new List<WorkspaceEdit>();
            if (Choice is { } choice && line.Command is ChoicesCommand owner)
            {
                var changed = owner with
                {
                    Choices = owner.Choices.SetItem(
                        line.Block[^1].Branch,
                        choice with
                        {
                            Text = Write(choice.Text, value, "choice", edits),
                        }
                    ),
                };
                Replace(line.Block[..^1], line.Block[^1].Index, changed, edits);
                return;
            }

            EventCommand? next = line.Command switch
            {
                SayCommand say => new SayCommand(Write(say.Text, value, "text", edits)),
                NoticeCommand notice => new NoticeCommand(Write(notice.Text, value, "notice", edits)),
                ChoicesCommand question => question with { Text = Write(question.Text, value, "question", edits) },
                TitleCommand title => new TitleCommand(Write(title.Title, value, "title", edits)),
                _ => null,
            };
            if (next is not null)
            {
                Replace(line.Block, line.Index, next, edits);
            }
        }
    }

    /// <summary>Whether the selected line waits.</summary>
    public bool HasTicks => Line is { IsHeader: false, Command: WaitCommand };

    /// <summary>How long it waits; the game runs 30 ticks a second.</summary>
    public int Ticks
    {
        get => Line?.Command is WaitCommand wait ? wait.Ticks : 1;
        set
        {
            if (!Document.Loading && HasTicks && value != Ticks && Line is { } line)
            {
                Replace(line.Block, line.Index, new WaitCommand(value), []);
            }
        }
    }

    public IReadOnlyList<string> SoundChoices => Catalogs.SoundChoices;

    public IReadOnlyList<string> SharedChoices => Catalogs.SharedChoices;

    public IReadOnlyList<string> ShopChoices => Catalogs.ShopChoices;

    public IReadOnlyList<string> BankChoices => Catalogs.BankChoices;

    public IReadOnlyList<string> StationChoices => Catalogs.StationChoices;

    public IReadOnlyList<string> SceneChoices => Catalogs.SceneChoices;
}
