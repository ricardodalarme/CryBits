using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// The event editor: pages, when each runs, how it looks, and its commands as an indented list. Every
/// change is staged at once as one undo step; showing an event stages nothing.
/// </summary>
public sealed partial class EventEditorForm : ViewModelBase
{
    private const string NoPicture = "(no picture)";
    private const string ThePlayer = "The player";
    private const string MapMusic = "(the map's own music)";

    // The order of the direction box; "towards" is offered only to a face command, last.
    private static readonly Direction[] Ways = [Direction.Up, Direction.Down, Direction.Left, Direction.Right];
    private DefinitionListColumn ConditionList => RuleLists.Conditions("Conditions", "Only when", _vocabulary);
    private DefinitionListColumn EffectList => RuleLists.Effects("Effects", "Then", _vocabulary);
    private ContentVocabulary _vocabulary = ContentVocabulary.BuiltIn;

    private readonly DefinitionForm _rules = new(typeof(ItemDefinition));
    private readonly Func<AssetId, string?>? _assetName;
    private IProjectSession? _session;
    private ContentSnapshot? _draft;
    private bool _loading;
    private int _page;
    private int _line = -1;
    private ImmutableArray<EventLine> _lines = [];
    private ImmutableArray<AssetId> _pictures = [];
    private ImmutableArray<AssetId> _sounds = [];
    private ImmutableArray<AssetId> _tracks = [];
    private ImmutableArray<ContentId<EventDefinition>> _shared = [];
    private ImmutableArray<ContentId<ShopDefinition>> _shops = [];
    private ImmutableArray<ContentId<BankDefinition>> _banks = [];
    private ImmutableArray<ContentId<CraftingStationDefinition>> _stations = [];
    private ImmutableArray<ContentId<CutsceneDefinition>> _scenes = [];
    private ImmutableArray<ContentId<NpcDefinition>> _npcs = [];
    private ImmutableArray<ContentId<VisualEffectDefinition>> _visuals = [];

    /// <summary>Creates the form.</summary>
    public EventEditorForm(Func<AssetId, string?>? assetName = null)
    {
        _assetName = assetName;
        AddPageCommand = new RelayCommand(() =>
            ChangePages(pages => pages.Add(new EventPage()), pages => pages.Length - 1)
        );
        CopyPageCommand = new RelayCommand(() =>
            ChangePages(pages => pages.Insert(_page + 1, pages[_page]), _ => _page + 1)
        );
        RemovePageCommand = new RelayCommand(
            () => ChangePages(pages => pages.RemoveAt(_page), pages => Math.Min(_page, pages.Length - 1)),
            () => Definition is { Pages.Length: > 1 }
        );
        MovePageUpCommand = new RelayCommand(() => MovePage(-1));
        MovePageDownCommand = new RelayCommand(() => MovePage(1));
        AddLineCommand = new RelayCommand(AddLine);
        RemoveLineCommand = new RelayCommand(RemoveLine);
        MoveLineUpCommand = new RelayCommand(() => MoveLine(-1));
        MoveLineDownCommand = new RelayCommand(() => MoveLine(1));
        AddChoiceCommand = new RelayCommand(AddChoice);
    }

    /// <summary>Raised after a change was staged.</summary>
    public event EventHandler? EditStaged;

    private static readonly string[] BuiltInCommandKinds =
    [
        "Say",
        "Choices",
        "Effects",
        "If",
        "Open shop",
        "Open bank",
        "Open crafting",
        "Cutscene",
        "Walk",
        "Face",
        "Spawn NPC",
        "Remove NPC",
        "Hide NPC",
        "Show NPC",
        "Show effect",
        "Change look",
        "Set title",
        "Name colour",
        "Give quest",
        "Finish quest",
        "Wait",
        "Notice",
        "Sound",
        "Music",
        "Repeat",
        "Break",
        "Call",
        "End",
    ];

    private Dictionary<string, Type> _customCommandTypes = [];

    /// <summary>The commands that can be added.</summary>
    public IReadOnlyList<string> CommandKinds { get; private set; } = BuiltInCommandKinds;

    /// <summary>The record-driven fields of a selected custom game command.</summary>
    public ObservableCollection<CustomCommandField> CustomFields { get; } = [];

    /// <summary>Whether the selected command is a custom game command with editable record fields.</summary>
    public bool HasCustomFields => CustomFields.Count > 0;

    /// <summary>What starts a page.</summary>
    public IReadOnlyList<string> Triggers { get; } =
    [
        "Talk key",
        "Stepping on it",
        "Stepping off it",
        "Arriving at the map",
        "First login",
        "Every login",
        "Level up",
        "Death",
        "Respawn",
        "Defeating a character",
        "Changing equipment",
        "Gaining an item",
        "Finishing a quest",
        "A variable changing",
        "A chat command",
    ];

    /// <summary>Where the picture is drawn.</summary>
    public IReadOnlyList<string> Layers { get; } = ["Same as characters", "Below characters", "Above characters"];

    /// <summary>The pictures a page can show.</summary>
    public IReadOnlyList<string> PictureChoices { get; private set; } = [NoPicture];

    /// <summary>The sounds a command can play.</summary>
    public IReadOnlyList<string> SoundChoices { get; private set; } = [];

    /// <summary>The columns of a condition list.</summary>
    public IReadOnlyList<PropertyGridListColumn> ConditionColumns { get; private set; } = [];

    /// <summary>The columns of an effect list.</summary>
    public IReadOnlyList<PropertyGridListColumn> EffectColumns { get; private set; } = [];

    /// <summary>The identity of the edited event.</summary>
    public Guid Id => Definition?.Id.Value ?? Guid.Empty;

    /// <summary>Whether the event is not in the project yet.</summary>
    public bool IsNew { get; private set; }

    /// <summary>Whether an event is shown.</summary>
    public bool HasDefinition => Definition is not null;

    /// <summary>The event as the form has it.</summary>
    public EventDefinition? Definition { get; private set; }

    /// <summary>The name a maker sees.</summary>
    public string Name
    {
        get => Definition is null ? string.Empty : Read(Definition.Name);
        set
        {
            if (Definition is null || _loading || string.IsNullOrWhiteSpace(value) || value == Name)
            {
                return;
            }

            var edits = new List<WorkspaceEdit>();
            Stage(Definition with { Name = Write(Definition.Name, value, "name", edits) }, edits);
        }
    }

    /// <summary>The page titles; the last page whose conditions hold is the one that runs.</summary>
    public IReadOnlyList<string> Pages =>
        Definition is null
            ? []
            : [.. Definition.Pages.Select(static (_, index) => FormattableString.Invariant($"Page {index + 1}"))];

    /// <summary>The page being edited.</summary>
    public int PageIndex
    {
        get => Definition is null ? -1 : _page;
        set
        {
            if (Definition is not null && !_loading && value != _page && (uint)value < (uint)Definition.Pages.Length)
            {
                _page = value;
                _line = -1;
                Show();
            }
        }
    }

    private EventPage? Page => Definition?.Pages[_page];

    /// <summary>What starts the page.</summary>
    public int TriggerIndex
    {
        get => (int)(Page?.Trigger ?? EventTrigger.Talk);
        set =>
            ChangePage(page =>
                (uint)value < (uint)Triggers.Count && value != (int)page.Trigger
                    ? page with
                    {
                        Trigger = (EventTrigger)value,
                        About = FirstAbout((EventTrigger)value),
                        Help = default,
                        Values = [],
                        CooldownSeconds = 0,
                    }
                    : page
            );
    }

    /// <summary>Whether nobody can walk through.</summary>
    public bool Blocks
    {
        get => Page?.Blocks ?? false;
        set => ChangePage(page => page with { Blocks = value });
    }

    /// <summary>Whether the player stands still while the page runs.</summary>
    public bool HoldsPlayer
    {
        get => Page?.HoldsPlayer ?? false;
        set => ChangePage(page => page with { HoldsPlayer = value });
    }

    /// <summary>Where the picture is drawn.</summary>
    public int LayerIndex
    {
        get => (int)(Page?.Layer ?? EventLayer.Same);
        set => ChangePage(page => (uint)value < (uint)Layers.Count ? page with { Layer = (EventLayer)value } : page);
    }

    /// <summary>The picture of the page.</summary>
    public int PictureIndex
    {
        get => Page is { } page ? _pictures.IndexOf(page.Picture) + 1 : 0;
        set
        {
            if (value >= 0 && value <= _pictures.Length)
            {
                ChangePage(page => page with { Picture = value == 0 ? AssetId.Empty : _pictures[value - 1] });
            }
        }
    }

    /// <summary>When the page applies.</summary>
    public PropertyGridListValue PageConditions
    {
        get => ConditionValue(Page is { } page ? page.Conditions : []);
        set => ChangePage(page => page with { Conditions = ConditionsOf(value) });
    }

    /// <summary>The page's commands as indented sentences.</summary>
    public ObservableCollection<EventLineRow> Lines { get; } = [];

    /// <summary>The selected line.</summary>
    public int LineIndex
    {
        get => _line;
        set
        {
            if (!_loading && value != _line && value >= -1 && value < _lines.Length)
            {
                _line = value;
                RaiseLine();
            }
        }
    }

    /// <summary>The kind the add button adds.</summary>
    public int NewKindIndex
    {
        get;
        set
        {
            if (value >= 0 && value < CommandKinds.Count)
            {
                SetProperty(ref field, value);
            }
        }
    }

    private EventLine? Line => (uint)_line < (uint)_lines.Length ? _lines[_line] : null;

    private EventChoice? Choice =>
        Line is { IsHeader: true, Command: ChoicesCommand question } line
            ? question.Choices[line.Block[^1].Branch]
            : null;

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
            if (_loading || !HasText || value is null || value == Text || Line is not { } line)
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
            if (!_loading && HasTicks && value != Ticks && Line is { } line)
            {
                Replace(line.Block, line.Index, new WaitCommand(value), []);
            }
        }
    }

    /// <summary>Whether the selected line does effects.</summary>
    public bool HasEffects => Line is { IsHeader: false, Command: EffectsCommand };

    /// <summary>What the selected line does.</summary>
    public PropertyGridListValue Effects
    {
        get => EffectValue(Line?.Command is EffectsCommand command ? command.Effects : []);
        set
        {
            if (!_loading && HasEffects && Line is { } line)
            {
                Replace(line.Block, line.Index, new EffectsCommand(EffectsOf(value)), []);
            }
        }
    }

    /// <summary>Whether the selected line has conditions of its own.</summary>
    public bool HasConditions => Choice is not null || Line is { IsHeader: false, Command: IfCommand };

    /// <summary>When the selected if or answer applies.</summary>
    public PropertyGridListValue Conditions
    {
        get => ConditionValue(Choice?.Conditions ?? (Line?.Command is IfCommand branch ? branch.Conditions : []));
        set
        {
            if (_loading || !HasConditions || Line is not { } line)
            {
                return;
            }

            var conditions = ConditionsOf(value);
            if (Choice is { } choice && line.Command is ChoicesCommand owner)
            {
                var changed = owner with
                {
                    Choices = owner.Choices.SetItem(line.Block[^1].Branch, choice with { Conditions = conditions }),
                };
                Replace(line.Block[..^1], line.Block[^1].Index, changed, []);
            }
            else if (line.Command is IfCommand branch)
            {
                Replace(line.Block, line.Index, branch with { Conditions = conditions }, []);
            }
        }
    }

    /// <summary>Whether the selected line plays a sound.</summary>
    public bool HasSound => Line is { IsHeader: false, Command: SoundCommand };

    /// <summary>The sound played.</summary>
    public int SoundIndex
    {
        get => Line?.Command is SoundCommand played ? _sounds.IndexOf(played.Sound) : -1;
        set
        {
            if (!_loading && HasSound && (uint)value < (uint)_sounds.Length && value != SoundIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new SoundCommand(_sounds[value]), []);
            }
        }
    }

    /// <summary>The other events, which a command can call.</summary>
    public IReadOnlyList<string> SharedChoices { get; private set; } = [];

    /// <summary>Whether the selected line calls a shared event.</summary>
    public bool HasCall => Line is { IsHeader: false, Command: CallCommand };

    /// <summary>The event called.</summary>
    public int CallIndex
    {
        get => Line?.Command is CallCommand call ? _shared.IndexOf(call.Event) : -1;
        set
        {
            if (!_loading && HasCall && (uint)value < (uint)_shared.Length && value != CallIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new CallCommand(_shared[value]), []);
            }
        }
    }

    /// <summary>The shops a command can open.</summary>
    public IReadOnlyList<string> ShopChoices { get; private set; } = [];

    /// <summary>Whether the selected line opens a shop.</summary>
    public bool HasShop => Line is { IsHeader: false, Command: ShopCommand };

    /// <summary>The shop opened.</summary>
    public int ShopIndex
    {
        get => Line?.Command is ShopCommand shop ? _shops.IndexOf(shop.Shop) : -1;
        set
        {
            if (!_loading && HasShop && (uint)value < (uint)_shops.Length && value != ShopIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new ShopCommand(_shops[value]), []);
            }
        }
    }

    /// <summary>The banks a command can open.</summary>
    public IReadOnlyList<string> BankChoices { get; private set; } = [];

    /// <summary>Whether the selected line opens a bank.</summary>
    public bool HasBank => Line is { IsHeader: false, Command: BankCommand };

    /// <summary>The bank opened.</summary>
    public int BankIndex
    {
        get => Line?.Command is BankCommand bank ? _banks.IndexOf(bank.Bank) : -1;
        set
        {
            if (!_loading && HasBank && (uint)value < (uint)_banks.Length && value != BankIndex && Line is { } line)
            {
                Replace(line.Block, line.Index, new BankCommand(_banks[value]), []);
            }
        }
    }

    /// <summary>The crafting places a command can open.</summary>
    public IReadOnlyList<string> StationChoices { get; private set; } = [];

    /// <summary>Whether the selected line opens a crafting place.</summary>
    public bool HasStation => Line is { IsHeader: false, Command: CraftingCommand };

    /// <summary>The crafting place opened.</summary>
    public int StationIndex
    {
        get => Line?.Command is CraftingCommand craft ? _stations.IndexOf(craft.Station) : -1;
        set
        {
            if (
                !_loading
                && HasStation
                && (uint)value < (uint)_stations.Length
                && value != StationIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new CraftingCommand(_stations[value]), []);
            }
        }
    }

    /// <summary>The cutscenes a command can play.</summary>
    public IReadOnlyList<string> SceneChoices { get; private set; } = [];

    /// <summary>Whether the selected line plays a cutscene.</summary>
    public bool HasScene => Line is { IsHeader: false, Command: CutsceneCommand };

    /// <summary>The cutscene played.</summary>
    public int SceneIndex
    {
        get => Line?.Command is CutsceneCommand scene ? _scenes.IndexOf(scene.Cutscene) : -1;
        set
        {
            if (
                !_loading
                && HasScene
                && (uint)value < (uint)_scenes.Length
                && value != SceneIndex
                && Line is { Command: CutsceneCommand played } line
            )
            {
                Replace(line.Block, line.Index, played with { Cutscene = _scenes[value] }, []);
            }
        }
    }

    /// <summary>Whether a character who has seen the cutscene sees it again.</summary>
    public bool SceneEveryTime
    {
        get => Line?.Command is CutsceneCommand { EveryTime: true };
        set
        {
            if (!_loading && Line is { Command: CutsceneCommand played } line && value != played.EveryTime)
            {
                Replace(line.Block, line.Index, played with { EveryTime = value }, []);
            }
        }
    }

    /// <summary>Who a walk or face command can move: the player, or a kind of NPC.</summary>
    public IReadOnlyList<string> WhoChoices { get; private set; } = [ThePlayer];

    /// <summary>Whether the selected line moves or turns someone.</summary>
    public bool HasWho => Line is { IsHeader: false, Command: WalkCommand or FaceCommand };

    /// <summary>Who it moves; zero is the player.</summary>
    public int WhoIndex
    {
        get =>
            Line?.Command switch
            {
                WalkCommand walk => walk.Npc.IsEmpty ? 0 : _npcs.IndexOf(walk.Npc) + 1,
                FaceCommand face => face.Npc.IsEmpty ? 0 : _npcs.IndexOf(face.Npc) + 1,
                _ => -1,
            };
        set
        {
            if (_loading || !HasWho || value < 0 || value > _npcs.Length || value == WhoIndex || Line is not { } line)
            {
                return;
            }

            var npc = value == 0 ? default : _npcs[value - 1];
            EventCommand next = line.Command is WalkCommand walk
                ? walk with
                {
                    Npc = npc,
                }
                : (FaceCommand)line.Command with
                {
                    Npc = npc,
                };
            Replace(line.Block, line.Index, next, []);
        }
    }

    /// <summary>The directions of the selected walk or face command.</summary>
    public IReadOnlyList<string> WayChoices =>
        Line?.Command is FaceCommand
            ? ["Up", "Down", "Left", "Right", "Towards the other"]
            : ["Up", "Down", "Left", "Right"];

    /// <summary>Which way it walks or turns.</summary>
    public int WayIndex
    {
        get =>
            Line?.Command switch
            {
                WalkCommand walk => Array.IndexOf(Ways, walk.Direction),
                FaceCommand face => face.Direction == Direction.None
                    ? Ways.Length
                    : Array.IndexOf(Ways, face.Direction),
                _ => -1,
            };
        set
        {
            if (
                _loading
                || !HasWho
                || (uint)value >= (uint)WayChoices.Count
                || value == WayIndex
                || Line is not { } line
            )
            {
                return;
            }

            var way = value < Ways.Length ? Ways[value] : Direction.None;
            EventCommand next = line.Command is WalkCommand walk
                ? walk with
                {
                    Direction = way,
                }
                : (FaceCommand)line.Command with
                {
                    Direction = way,
                };
            Replace(line.Block, line.Index, next, []);
        }
    }

    /// <summary>Whether the selected line walks.</summary>
    public bool HasTiles => Line is { IsHeader: false, Command: WalkCommand };

    /// <summary>How many tiles it walks.</summary>
    public int Tiles
    {
        get => Line?.Command is WalkCommand walk ? walk.Tiles : 1;
        set
        {
            if (!_loading && value != Tiles && Line is { Command: WalkCommand walk } line && HasTiles)
            {
                Replace(line.Block, line.Index, walk with { Tiles = value }, []);
            }
        }
    }

    /// <summary>What a music command can play; the first is the map's own.</summary>
    public IReadOnlyList<string> MusicChoices { get; private set; } = [MapMusic];

    /// <summary>Whether the selected line changes the music.</summary>
    public bool HasMusic => Line is { IsHeader: false, Command: MusicCommand };

    /// <summary>The music chosen.</summary>
    public int MusicIndex
    {
        get => Line?.Command is MusicCommand music ? (music.Music.IsEmpty ? 0 : _tracks.IndexOf(music.Music) + 1) : -1;
        set
        {
            if (
                !_loading
                && HasMusic
                && value >= 0
                && value <= _tracks.Length
                && value != MusicIndex
                && Line is { } line
            )
            {
                Replace(line.Block, line.Index, new MusicCommand(value == 0 ? AssetId.Empty : _tracks[value - 1]), []);
            }
        }
    }

    /// <summary>The visual effects a command can show.</summary>
    public IReadOnlyList<string> VisualChoices { get; private set; } = [];

    /// <summary>Whether the selected line shows a visual effect.</summary>
    public bool HasVisual => Line is { IsHeader: false, Command: VisualCommand };

    /// <summary>The effect shown.</summary>
    public int VisualIndex
    {
        get => Line?.Command is VisualCommand visual ? _visuals.IndexOf(visual.Visual) : -1;
        set
        {
            if (
                !_loading
                && (uint)value < (uint)_visuals.Length
                && value != VisualIndex
                && Line is { IsHeader: false, Command: VisualCommand visual } line
            )
            {
                Replace(line.Block, line.Index, visual with { Visual = _visuals[value] }, []);
            }
        }
    }

    /// <summary>Where an effect can play: on the player, the event, or a kind of NPC.</summary>
    public IReadOnlyList<string> PlaceChoices { get; private set; } = [ThePlayer];

    /// <summary>Where the effect plays.</summary>
    public int PlaceIndex
    {
        get =>
            Line?.Command is VisualCommand visual
                ? visual.AtEvent
                    ? 1
                    : visual.Npc.IsEmpty
                        ? 0
                        : _npcs.IndexOf(visual.Npc) + 2
                : -1;
        set
        {
            if (
                !_loading
                && value >= 0
                && value < _npcs.Length + 2
                && value != PlaceIndex
                && Line is { IsHeader: false, Command: VisualCommand visual } line
            )
            {
                var next = visual with { AtEvent = value == 1, Npc = value < 2 ? default : _npcs[value - 2] };
                Replace(line.Block, line.Index, next, []);
            }
        }
    }

    /// <summary>Whether another answer can be added.</summary>
    public bool CanAddChoice =>
        Line?.Command is ChoicesCommand question && question.Choices.Length < EventDefinition.MaxChoices;

    /// <summary>Adds a page after the others.</summary>
    public RelayCommand AddPageCommand { get; }

    /// <summary>Copies the page being edited.</summary>
    public RelayCommand CopyPageCommand { get; }

    /// <summary>Removes the page being edited.</summary>
    public RelayCommand RemovePageCommand { get; }

    /// <summary>Moves the page earlier.</summary>
    public RelayCommand MovePageUpCommand { get; }

    /// <summary>Moves the page later, where it wins over the ones before.</summary>
    public RelayCommand MovePageDownCommand { get; }

    /// <summary>Adds a command after the selected line, or into the selected block.</summary>
    public RelayCommand AddLineCommand { get; }

    /// <summary>Removes the selected command or answer.</summary>
    public RelayCommand RemoveLineCommand { get; }

    /// <summary>Moves the selected command up in its block.</summary>
    public RelayCommand MoveLineUpCommand { get; }

    /// <summary>Moves the selected command down in its block.</summary>
    public RelayCommand MoveLineDownCommand { get; }

    /// <summary>Adds an answer to the selected question.</summary>
    public RelayCommand AddChoiceCommand { get; }

    /// <summary>Attaches or detaches a workspace session.</summary>
    public void AttachSession(IProjectSession? session)
    {
        _session = session;
        _vocabulary = session?.Vocabulary ?? ContentVocabulary.BuiltIn;
        RefreshCommandKinds();
        if (session is not null && session.TryGetDraftSnapshot(out var snapshot))
        {
            UpdateDraft(snapshot);
        }
        else
        {
            _draft = null;
        }
    }

    private void RefreshCommandKinds()
    {
        var custom = new Dictionary<string, Type>(StringComparer.Ordinal);
        var kinds = new List<string>(BuiltInCommandKinds);
        foreach (var entry in _vocabulary.Of<EventCommand>())
        {
            if (ContentVocabulary.BuiltIn.TryGetName(entry.Type, out _))
            {
                continue;
            }

            custom[entry.Name] = entry.Type;
            kinds.Add(entry.Name);
        }

        _customCommandTypes = custom;
        CommandKinds = kinds;
        if (NewKindIndex >= CommandKinds.Count)
        {
            NewKindIndex = 0;
        }

        OnPropertyChanged(nameof(CommandKinds));
    }

    private static bool IsCustomCommand(EventCommand command) =>
        !ContentVocabulary.BuiltIn.TryGetName(command.GetType(), out _);

    /// <summary>Shows an event of the project.</summary>
    public void Load(EventDefinition definition, ContentSnapshot draft)
    {
        ArgumentNullException.ThrowIfNull(definition);
        UpdateDraft(draft);
        if (Definition?.Id != definition.Id)
        {
            _page = 0;
            _line = -1;
        }

        Definition = definition;
        IsNew = false;
        Show();
    }

    /// <summary>Starts an event with one empty page. It joins the project with its first change.</summary>
    public void StartNew(ContentSnapshot draft)
    {
        UpdateDraft(draft);
        Definition = new EventDefinition
        {
            Id = new ContentId<EventDefinition>(Guid.CreateVersion7()),
            Name = LocalizationKey.Empty,
            Pages = [new EventPage()],
        };
        IsNew = true;
        _page = 0;
        _line = -1;
        Show();
    }

    /// <summary>Stages a new event that was not changed yet.</summary>
    public bool Commit()
    {
        if (!IsNew || Definition is null)
        {
            return false;
        }

        var edits = new List<WorkspaceEdit>();
        var named = Definition.Name.IsEmpty
            ? Definition with
            {
                Name = Write(Definition.Name, "New event", "name", edits),
            }
            : Definition;
        return Stage(named, edits);
    }

    /// <summary>Shows nothing.</summary>
    public void Clear()
    {
        Definition = null;
        IsNew = false;
        _line = -1;
        Show();
    }

    /// <summary>Follows undo, redo and changes made elsewhere.</summary>
    public void Sync(ContentSnapshot? draft, EventDefinition? definition)
    {
        if (_loading)
        {
            return;
        }

        UpdateDraft(draft);
        if (definition is not null)
        {
            Load(definition, draft!);
        }
        else if (!IsNew && Definition is not null)
        {
            Clear();
        }
    }

    private void UpdateDraft(ContentSnapshot? draft)
    {
        _draft = draft;
        _rules.Sync(draft, null, sameId: true);
        ConditionColumns = [.. ConditionList.NestedColumns.Select(_rules.GridColumn)];
        EffectColumns = [.. EffectList.NestedColumns.Select(_rules.GridColumn)];

        var assets = draft?.Assets.Items ?? [];
        (Guid, string) Named(AssetDescriptor asset) =>
            (asset.Id.Value, _assetName?.Invoke(asset.Id) ?? asset.Id.Value.ToString("D"));
        var pictures = assets
            .Where(static asset => asset.Kind == AssetKind.Texture)
            .Select(Named)
            .OrderBy(static a => a.Item2)
            .ToList();
        var sounds = assets
            .Where(static asset => asset.Kind == AssetKind.Sound)
            .Select(Named)
            .OrderBy(static a => a.Item2)
            .ToList();
        _pictures = [.. pictures.Select(static picture => new AssetId(picture.Item1))];
        _sounds = [.. sounds.Select(static sound => new AssetId(sound.Item1))];
        var tracks = assets
            .Where(static asset => asset.Kind == AssetKind.Music)
            .Select(Named)
            .OrderBy(static a => a.Item2)
            .ToList();
        _tracks = [.. tracks.Select(static track => new AssetId(track.Item1))];
        MusicChoices = [MapMusic, .. tracks.Select(static track => track.Item2)];
        PictureChoices = [NoPicture, .. pictures.Select(static picture => picture.Item2)];
        SoundChoices = [.. sounds.Select(static sound => sound.Item2)];

        var shops = (draft?.Definitions.Shops.Items ?? [])
            .Select(shop => (shop.Id, Name: Read(shop.Name)))
            .OrderBy(static shop => shop.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _shops = [.. shops.Select(static shop => shop.Id)];
        ShopChoices = [.. shops.Select(static shop => shop.Name)];

        var banks = (draft?.Definitions.Get<BankDefinition>().Items ?? [])
            .Select(bank => (bank.Id, Name: Read(bank.Name)))
            .OrderBy(static bank => bank.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _banks = [.. banks.Select(static bank => bank.Id)];
        BankChoices = [.. banks.Select(static bank => bank.Name)];
        var stations = (draft?.Definitions.Get<CraftingStationDefinition>().Items ?? [])
            .Select(station => (station.Id, Name: Read(station.Name)))
            .OrderBy(static station => station.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _stations = [.. stations.Select(static station => station.Id)];
        StationChoices = [.. stations.Select(static station => station.Name)];

        var scenes = (draft?.Definitions.Get<CutsceneDefinition>().Items ?? [])
            .Select(scene => (scene.Id, Name: Read(scene.Name)))
            .OrderBy(static scene => scene.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _scenes = [.. scenes.Select(static scene => scene.Id)];
        SceneChoices = [.. scenes.Select(static scene => scene.Name)];

        var npcs = (draft?.Definitions.Npcs.Items ?? [])
            .Select(npc => (npc.Id, Name: Read(npc.Name)))
            .OrderBy(static npc => npc.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _npcs = [.. npcs.Select(static npc => npc.Id)];
        NpcChoices = [.. npcs.Select(static npc => npc.Name)];
        WhoChoices = [ThePlayer, .. npcs.Select(static npc => npc.Name)];
        PlaceChoices = [ThePlayer, "This event", .. npcs.Select(static npc => npc.Name)];

        var visuals = (draft?.Definitions.VisualEffects.Items ?? [])
            .Select(visual => (visual.Id, Name: Read(visual.Name)))
            .OrderBy(static visual => visual.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _visuals = [.. visuals.Select(static visual => visual.Id)];
        VisualChoices = [.. visuals.Select(static visual => visual.Name)];
        ReadCharacterChoices();
    }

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

    private void ChangePage(Func<EventPage, EventPage> change)
    {
        if (!_loading && Definition is not null && Page is { } page)
        {
            Stage(Definition with { Pages = Definition.Pages.SetItem(_page, change(page)) }, []);
        }
    }

    private void ChangePages(
        Func<ImmutableArray<EventPage>, ImmutableArray<EventPage>> change,
        Func<ImmutableArray<EventPage>, int> select
    )
    {
        if (Definition is null)
        {
            return;
        }

        var pages = change(Definition.Pages);
        if (pages.Length is 0 or > EventDefinition.MaxPages)
        {
            return;
        }

        _page = select(pages);
        _line = -1;
        Stage(Definition with { Pages = pages }, []);
    }

    private void MovePage(int by)
    {
        var target = _page + by;
        if (Definition is not null && (uint)target < (uint)Definition.Pages.Length)
        {
            ChangePages(pages => pages.SetItem(_page, pages[target]).SetItem(target, pages[_page]), _ => target);
        }
    }

    // Stages a page's new commands and leaves the given place selected.
    private void Commands(
        ImmutableArray<EventCommand> commands,
        ImmutableArray<EventBlockStep> block,
        int index,
        List<WorkspaceEdit> edits
    )
    {
        if (Definition is null || Page is not { } page)
        {
            return;
        }

        var lines = EventCommandTree.Lines(commands);
        var place = new EventLine(block, index, 0, new EndCommand());
        _line = -1;
        for (var at = 0; at < lines.Length; at++)
        {
            if (lines[at].SamePlace(place))
            {
                _line = at;
            }
        }

        if (
            !Stage(
                Definition with
                {
                    Pages = Definition.Pages.SetItem(_page, page with { Commands = commands }),
                },
                edits
            )
        )
        {
            Show();
        }
    }

    private void Replace(
        ImmutableArray<EventBlockStep> block,
        int index,
        EventCommand command,
        List<WorkspaceEdit> edits
    )
    {
        if (Page is not { } page)
        {
            return;
        }

        var commands = EventCommandTree.Change(page.Commands, block, list => list.SetItem(index, command));
        var selected = Line!;
        Commands(commands, selected.Block, selected.Index, edits);
    }

    private void AddLine()
    {
        if (Page is not { } page)
        {
            return;
        }

        var edits = new List<WorkspaceEdit>();
        var command = CommandKinds[NewKindIndex] switch
        {
            "Say" => new SayCommand(Write(default, "...", "text", edits)),
            "Choices" => new ChoicesCommand(
                Write(default, "What will you do?", "question", edits),
                [
                    new EventChoice(Write(default, "Yes", "choice", edits), [], []),
                    new EventChoice(Write(default, "No", "choice", edits), [], []),
                ]
            ),
            "Effects" => new EffectsCommand([
                new SetVariableEffect("self.done", VariableScope.Character, VariableOperation.Set, 1),
            ]),
            "If" => new IfCommand([new VariableCondition("self.done")], [], []),
            "Repeat" => new RepeatCommand([new BreakCommand()]),
            "Break" => new BreakCommand(),
            "Wait" => new WaitCommand(TickRate.DefaultHertz),
            "Notice" => new NoticeCommand(Write(default, "...", "notice", edits)),
            "Open shop" => new ShopCommand(_shops.IsEmpty ? default : _shops[0]),
            "Open bank" => new BankCommand(_banks.IsEmpty ? default : _banks[0]),
            "Open crafting" => new CraftingCommand(_stations.IsEmpty ? default : _stations[0]),
            "Cutscene" => new CutsceneCommand(_scenes.IsEmpty ? default : _scenes[0]),
            "Walk" => new WalkCommand(default, Direction.Down, 2),
            "Face" => new FaceCommand(default, Direction.None),
            "Spawn NPC" => new SpawnNpcCommand(FirstNpc, 1),
            "Remove NPC" => new RemoveNpcCommand(FirstNpc),
            "Hide NPC" => new HideNpcCommand(FirstNpc, true),
            "Show NPC" => new HideNpcCommand(FirstNpc, false),
            "Music" => new MusicCommand(AssetId.Empty),
            "Change look" => new LookCommand(_looks.IsEmpty ? default : _looks[0]),
            "Set title" => new TitleCommand(Write(default, "Hero", "title", edits)),
            "Name colour" => new NameColorCommand(new LookTint(255, 215, 0)),
            "Give quest" => new QuestCommand(_quests.IsEmpty ? default : _quests[0], Finish: false),
            "Finish quest" => new QuestCommand(_quests.IsEmpty ? default : _quests[0], Finish: true),
            "Show effect" => new VisualCommand(_visuals.IsEmpty ? default : _visuals[0], AtEvent: true, default),
            "Call" => new CallCommand(_shared.IsEmpty ? default : _shared[0]),
            "Sound" => new SoundCommand(_sounds.IsEmpty ? AssetId.Empty : _sounds[0]),
            var kind when _customCommandTypes.TryGetValue(kind, out var customType) => (EventCommand)
                RuleRows.Build(customType, []),
            _ => new EndCommand(),
        };
        if (
            command is SoundCommand { Sound.IsEmpty: true }
            || (command is CallCommand && _shared.IsEmpty)
            || (command is ShopCommand && _shops.IsEmpty)
            || (command is BankCommand && _banks.IsEmpty)
            || (command is CraftingCommand && _stations.IsEmpty)
            || (command is CutsceneCommand && _scenes.IsEmpty)
            || (command is VisualCommand && _visuals.IsEmpty)
            || (command is LookCommand && _looks.IsEmpty)
            || (command is QuestCommand && _quests.IsEmpty)
            || (command is SpawnNpcCommand or RemoveNpcCommand or HideNpcCommand && _npcs.IsEmpty)
        )
        {
            return;
        }

        var (block, index) = Line switch
        {
            null => (ImmutableArray<EventBlockStep>.Empty, EventCommandTree.Block(page.Commands, []).Length),
            { IsHeader: true } header => (header.Block, EventCommandTree.Block(page.Commands, header.Block).Length),
            var line => (line.Block, line.Index + 1),
        };
        Commands(
            EventCommandTree.Change(page.Commands, block, list => list.Insert(index, command)),
            block,
            index,
            edits
        );
    }

    private void RemoveLine()
    {
        if (Page is not { } page || Line is not { } line)
        {
            return;
        }

        if (line.IsHeader)
        {
            // Only an answer can go; then and else belong to their if.
            if (line.Command is ChoicesCommand question && question.Choices.Length > 1)
            {
                var step = line.Block[^1];
                var fewer = question with { Choices = question.Choices.RemoveAt(step.Branch) };
                var outer = line.Block[..^1];
                Commands(
                    EventCommandTree.Change(page.Commands, outer, list => list.SetItem(step.Index, fewer)),
                    outer,
                    step.Index,
                    []
                );
            }

            return;
        }

        var commands = EventCommandTree.Change(page.Commands, line.Block, list => list.RemoveAt(line.Index));
        var left = EventCommandTree.Block(commands, line.Block).Length;
        Commands(commands, line.Block, Math.Min(line.Index, left - 1), []);
    }

    private void MoveLine(int by)
    {
        if (Page is not { } page || Line is not { IsHeader: false } line)
        {
            return;
        }

        var target = line.Index + by;
        var block = EventCommandTree.Block(page.Commands, line.Block);
        if ((uint)target >= (uint)block.Length)
        {
            return;
        }

        var commands = EventCommandTree.Change(page.Commands, line.Block, list =>
            list.SetItem(line.Index, list[target]).SetItem(target, list[line.Index])
        );
        Commands(commands, line.Block, target, []);
    }

    private void AddChoice()
    {
        if (Page is not { } page || Line is not { Command: ChoicesCommand question } line || !CanAddChoice)
        {
            return;
        }

        var (outer, at) = line.IsHeader ? (line.Block[..^1], line.Block[^1].Index) : (line.Block, line.Index);
        var edits = new List<WorkspaceEdit>();
        var more = question with
        {
            Choices = question.Choices.Add(new EventChoice(Write(default, "Maybe", "choice", edits), [], [])),
        };
        var commands = EventCommandTree.Change(page.Commands, outer, list => list.SetItem(at, more));
        Commands(commands, outer.Add(new EventBlockStep(at, more.Choices.Length - 1)), -1, edits);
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
                WaitCommand wait => FormattableString.Invariant($"Wait {wait.Ticks} ticks"),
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

    private void RebuildCustomFields()
    {
        CustomFields.Clear();
        if (Line is not { IsHeader: false, Command: { } command } selected || !IsCustomCommand(command))
        {
            return;
        }

        var fields = RuleFields.Describe(command.GetType());
        foreach (var field in fields)
        {
            var current = RecordAccess.GetPath(command, field.Path);
            var text = current switch
            {
                null => string.Empty,
                IFormattable formattable => formattable.ToString(
                    null,
                    System.Globalization.CultureInfo.InvariantCulture
                ),
                _ => current.ToString() ?? string.Empty,
            };
            CustomFields.Add(
                new CustomCommandField(field.Label, field.Path, text, next => ApplyCustomField(selected, field, next))
            );
        }
    }

    private void ApplyCustomField(EventLine selected, RuleField field, string text)
    {
        if (_loading || selected.Command is not { } command)
        {
            return;
        }

        object? value;
        try
        {
            value =
                string.IsNullOrEmpty(text)
                && (!field.ValueType.IsValueType || Nullable.GetUnderlyingType(field.ValueType) is not null)
                    ? null
                    : RecordAccess.Coerce(text, field.ValueType);
        }
        catch (Exception exception)
            when (exception is ArgumentException or FormatException or InvalidOperationException)
        {
            return;
        }

        try
        {
            var updated = field.Path.Contains('.', StringComparison.Ordinal)
                ? (EventCommand)RecordAccess.SetPath(command, field.Path, value)
                : (EventCommand)RecordAccess.SetMember(command, field.Path, value);
            Replace(selected.Block, selected.Index, updated, []);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // Keep the previous value when the field cannot accept the typed text.
        }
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

    private PropertyGridListValue ConditionValue(ImmutableArray<Condition> conditions) =>
        (PropertyGridListValue)
            _rules.GridValue(
                ConditionList with
                {
                    Getter = _ => ConditionRow.From(conditions, _vocabulary),
                },
                conditions
            )!;

    private PropertyGridListValue EffectValue(ImmutableArray<Effect> effects) =>
        (PropertyGridListValue)
            _rules.GridValue(EffectList with { Getter = _ => EffectRow.From(effects, _vocabulary) }, effects)!;

    private ImmutableArray<Condition> ConditionsOf(PropertyGridListValue value) =>
        ConditionRow.Build(
            (ImmutableArray<ConditionRow>)
                _rules.ModelValue(
                    ConditionList with
                    {
                        Getter = static _ => ImmutableArray<ConditionRow>.Empty,
                    },
                    value,
                    value
                )!
        );

    private ImmutableArray<Effect> EffectsOf(PropertyGridListValue value) =>
        EffectRow.Build(
            (ImmutableArray<EffectRow>)
                _rules.ModelValue(
                    EffectList with
                    {
                        Getter = static _ => ImmutableArray<EffectRow>.Empty,
                    },
                    value,
                    value
                )!
        );
}

/// <summary>One command line of the list.</summary>
public sealed class EventLineRow : ViewModelBase
{
    /// <summary>The command as a sentence, indented under what holds it.</summary>
    public string Text
    {
        get;
        set => SetProperty(ref field, value);
    } = string.Empty;
}

/// <summary>One editable field of a custom game event command.</summary>
/// <param name="label">The words a game maker reads.</param>
/// <param name="path">The property path on the command record.</param>
/// <param name="value">The initial value as text.</param>
/// <param name="apply">Writes the updated text back to the command.</param>
public sealed class CustomCommandField(string label, string path, string value, Action<string> apply) : ViewModelBase
{
    /// <summary>The words a game maker reads.</summary>
    public string Label { get; } = label;

    /// <summary>The property path on the command record.</summary>
    public string Path { get; } = path;

    /// <summary>The field value edited as text.</summary>
    public string Value
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                apply(value);
            }
        }
    } = value;
}
