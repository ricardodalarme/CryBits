using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Animations;

/// <summary>Cuts character sheets into animations and plays them.</summary>
/// <remarks>
/// Choosing a sheet or a pattern changes nothing: only <see cref="CutCommand"/> edits the game. The
/// cutting, clip editing, marks, wardrobe and preview each live in their own class; this view model
/// forwards their controls to the window.
/// </remarks>
public sealed class AnimationsViewModel : EditorModuleViewModel
{
    /// <summary>Creates the module.</summary>
    public AnimationsViewModel(EditorAssetImageSource images)
        : base("animations", "Animations", "Cut character sheets into animations and watch them.")
    {
        ArgumentNullException.ThrowIfNull(images);
        Images = images;
        Cutter = new AnimationSheetCutter(this, images);
        ClipEditor = new AnimationClipEditor(this);
        MarkSet = new AnimationMarkEditor(this);
        Outfit = new AnimationWardrobe(this);
        Preview = new AnimationPreview(this, images);
        Cutter.PropertyChanged += OnHelperChanged;
        ClipEditor.PropertyChanged += OnHelperChanged;
        MarkSet.PropertyChanged += OnHelperChanged;
        Outfit.PropertyChanged += OnHelperChanged;
        Preview.PropertyChanged += OnHelperChanged;
    }

    /// <summary>Raised after an edit, so the shell validates.</summary>
    public event EventHandler? EditStaged;

    /// <summary>Puts the chosen files together into a sheet of the open game.</summary>
    public Func<IReadOnlyList<string>, Task>? ImportPictures { get; init; }

    internal IProjectSession? Session { get; private set; }

    internal EditorAssetImageSource Images { get; }

    internal AssetCatalog Assets { get; private set; } = AssetCatalog.Empty;

    internal int TileSize { get; private set; } = 32;

    internal bool Reloading { get; set; }

    internal AnimationSheetCutter Cutter { get; }

    internal AnimationClipEditor ClipEditor { get; }

    internal AnimationMarkEditor MarkSet { get; }

    internal AnimationWardrobe Outfit { get; }

    internal AnimationPreview Preview { get; }

    /// <summary>The character sheets of the game.</summary>
    public IReadOnlyList<SheetEntry> Sheets => Cutter.Sheets;

    /// <summary>The ready cutting patterns.</summary>
    public IReadOnlyList<PatternChoice> Patterns => Cutter.Patterns;

    /// <summary>The direction orders of the patterns that do not fix one.</summary>
    public IReadOnlyList<OrderChoice> Orders => Cutter.Orders;

    /// <summary>The characters of an eight character sheet.</summary>
    public IReadOnlyList<int> Characters => Cutter.Characters;

    /// <summary>Cuts the chosen sheet into idle and walk animations.</summary>
    public RelayCommand CutCommand => Cutter.CutCommand;

    /// <summary>Starts or stops the preview.</summary>
    public RelayCommand PlayPauseCommand => Preview.PlayPauseCommand;

    /// <summary>Shows the next picture while paused.</summary>
    public RelayCommand StepCommand => Preview.StepCommand;

    /// <summary>The chosen sheet.</summary>
    public SheetEntry? SelectedSheet
    {
        get => Cutter.SelectedSheet;
        set => Cutter.SelectedSheet = value;
    }

    /// <summary>The pattern the next cut uses.</summary>
    public PatternChoice Pattern
    {
        get => Cutter.Pattern;
        set => Cutter.Pattern = value;
    }

    /// <summary>The direction order the next cut uses.</summary>
    public OrderChoice Order
    {
        get => Cutter.Order;
        set => Cutter.Order = value;
    }

    /// <summary>Which character of an eight character sheet the next cut takes.</summary>
    public int Character
    {
        get => Cutter.Character;
        set => Cutter.Character = value;
    }

    /// <summary>How many pictures each direction has, for the patterns that do not fix it.</summary>
    public int Pictures
    {
        get => Cutter.Pictures;
        set => Cutter.Pictures = value;
    }

    /// <summary>Empty pixels around the sheet the next cut leaves out.</summary>
    public int Edge
    {
        get => Cutter.Edge;
        set => Cutter.Edge = value;
    }

    /// <summary>Empty pixels between pictures the next cut leaves out.</summary>
    public int Gap
    {
        get => Cutter.Gap;
        set => Cutter.Gap = value;
    }

    /// <summary>Whether <see cref="Character"/> matters.</summary>
    public bool NeedsCharacter => Cutter.NeedsCharacter;

    /// <summary>Whether <see cref="Pictures"/> matters.</summary>
    public bool NeedsPictures => Cutter.NeedsPictures;

    /// <summary>Whether <see cref="Order"/> matters.</summary>
    public bool NeedsOrder => Cutter.NeedsOrder;

    /// <summary>The animations of the chosen sheet.</summary>
    public IReadOnlyList<string> Clips => ClipEditor.Clips;

    /// <summary>The animation being watched.</summary>
    public string? SelectedClip
    {
        get => ClipEditor.SelectedClip;
        set => ClipEditor.SelectedClip = value;
    }

    /// <summary>The sheet as the game plays it, or <see langword="null"/> when it is not cut.</summary>
    public AssetDescriptor? Shown => Preview.Shown;

    /// <summary>The image file of the chosen sheet.</summary>
    public string? ImagePath => Preview.ImagePath;

    /// <summary>What the chosen sheet holds, in words.</summary>
    public string Summary => Preview.Summary;

    /// <summary>Whether the preview runs.</summary>
    public bool IsPlaying
    {
        get => Preview.IsPlaying;
        set => Preview.IsPlaying = value;
    }

    /// <summary>The label of the play button.</summary>
    public string PlayText => Preview.PlayText;

    /// <summary>Whether the preview runs at a quarter of the speed.</summary>
    public bool IsSlow
    {
        get => Preview.IsSlow;
        set => Preview.IsSlow = value;
    }

    /// <summary>Whether the preview also shows the step before, lightly.</summary>
    public bool ShowPrevious
    {
        get => Preview.ShowPrevious;
        set => Preview.ShowPrevious = value;
    }

    /// <summary>The preview clock, in game ticks.</summary>
    public long Tick => Preview.Tick;

    /// <summary>The steps of the chosen animation.</summary>
    public IReadOnlyList<StepRow> Steps => ClipEditor.Steps;

    /// <summary>The directions of the chosen sheet.</summary>
    public IReadOnlyList<FacingChoice> Facings => ClipEditor.Facings;

    /// <summary>How many directions a sheet may have.</summary>
    public IReadOnlyList<int> DirectionCounts => ClipEditor.DirectionCounts;

    /// <summary>Adds an animation named <see cref="NewName"/>.</summary>
    public RelayCommand AddClipCommand => ClipEditor.AddClipCommand;

    /// <summary>Renames the chosen animation to <see cref="NewName"/>.</summary>
    public RelayCommand RenameClipCommand => ClipEditor.RenameClipCommand;

    /// <summary>Deletes the chosen animation.</summary>
    public RelayCommand DeleteClipCommand => ClipEditor.DeleteClipCommand;

    /// <summary>Repeats the chosen step.</summary>
    public RelayCommand AddStepCommand => ClipEditor.AddStepCommand;

    /// <summary>Removes the chosen step.</summary>
    public RelayCommand RemoveStepCommand => ClipEditor.RemoveStepCommand;

    /// <summary>Moves the chosen step one place earlier.</summary>
    public RelayCommand EarlierCommand => ClipEditor.EarlierCommand;

    /// <summary>Moves the chosen step one place later.</summary>
    public RelayCommand LaterCommand => ClipEditor.LaterCommand;

    /// <summary>Gives every step the time of the chosen one.</summary>
    public RelayCommand SameTimeCommand => ClipEditor.SameTimeCommand;

    /// <summary>Draws the chosen side as the other one flipped, in every animation.</summary>
    public RelayCommand MirrorCommand => ClipEditor.MirrorCommand;

    /// <summary>What <see cref="MirrorCommand"/> does for the chosen direction.</summary>
    public string MirrorText => ClipEditor.MirrorText;

    /// <summary>The name for a new or renamed animation.</summary>
    public string NewName
    {
        get => ClipEditor.NewName;
        set => ClipEditor.NewName = value;
    }

    /// <summary>The direction whose pictures are listed.</summary>
    public FacingChoice? SelectedFacing
    {
        get => ClipEditor.SelectedFacing;
        set => ClipEditor.SelectedFacing = value;
    }

    /// <summary>The chosen step, from 0.</summary>
    public int SelectedStep
    {
        get => ClipEditor.SelectedStep;
        set => ClipEditor.SelectedStep = value;
    }

    /// <summary>How many directions the chosen sheet has. Changing it changes every animation.</summary>
    public int DirectionCount
    {
        get => ClipEditor.DirectionCount;
        set => ClipEditor.DirectionCount = value;
    }

    /// <summary>How long the chosen step stays, in thousandths of a second.</summary>
    public int Milliseconds
    {
        get => ClipEditor.Milliseconds;
        set => ClipEditor.Milliseconds = value;
    }

    /// <summary>Whether the chosen animation starts over after its last step.</summary>
    public bool Repeats
    {
        get => ClipEditor.Repeats;
        set => ClipEditor.Repeats = value;
    }

    /// <summary>Whether picking a picture moves every direction the same way.</summary>
    public bool AllDirections
    {
        get => ClipEditor.AllDirections;
        set => ClipEditor.AllDirections = value;
    }

    /// <summary>What the game does with the chosen animation.</summary>
    public string ClipHint => ClipEditor.ClipHint;

    /// <summary>The places a picture can have.</summary>
    public IReadOnlyList<string> PointChoices => ClipEditor.PointChoices;

    /// <summary>The place a click puts down.</summary>
    public string SelectedPoint
    {
        get => ClipEditor.SelectedPoint;
        set => ClipEditor.SelectedPoint = value;
    }

    /// <summary>The picture of the chosen step, facing the chosen way.</summary>
    public AnimationFrame? StepPicture => ClipEditor.StepPicture;

    /// <summary>The hand or head on that picture, as the game would use it.</summary>
    public (int X, int Y)? StepAnchor => ClipEditor.StepAnchor;

    /// <summary>Whether that picture has the place set, not guessed from another.</summary>
    public bool HasOwnAnchor => ClipEditor.HasOwnAnchor;

    /// <summary>What the point shows.</summary>
    public string AnchorHint => ClipEditor.AnchorHint;

    /// <summary>Takes the point off the chosen picture.</summary>
    public RelayCommand RemovePointCommand => ClipEditor.RemovePointCommand;

    /// <summary>Puts the point of the chosen picture on every step facing the same way.</summary>
    public RelayCommand CopyPointCommand => ClipEditor.CopyPointCommand;

    /// <summary>The animations that can follow the chosen one.</summary>
    public IReadOnlyList<string> NextChoices => MarkSet.NextChoices;

    /// <summary>The sounds a step can play.</summary>
    public IReadOnlyList<MarkChoice> Sounds => MarkSet.Sounds;

    /// <summary>The visual effects a step can start.</summary>
    public IReadOnlyList<MarkChoice> Effects => MarkSet.Effects;

    /// <summary>The animation that follows the chosen one.</summary>
    public string? SelectedNext
    {
        get => MarkSet.SelectedNext;
        set => MarkSet.SelectedNext = value;
    }

    /// <summary>Whether something can follow: an animation that repeats never ends.</summary>
    public bool CanHaveNext => MarkSet.CanHaveNext;

    /// <summary>Whether the blow lands at the chosen step.</summary>
    public bool HitHere
    {
        get => MarkSet.HitHere;
        set => MarkSet.HitHere = value;
    }

    /// <summary>Whether a sound plays at the chosen step.</summary>
    public bool SoundHere
    {
        get => MarkSet.SoundHere;
        set => MarkSet.SoundHere = value;
    }

    /// <summary>Which sound plays at the chosen step.</summary>
    public MarkChoice? SelectedSound
    {
        get => MarkSet.SelectedSound;
        set => MarkSet.SelectedSound = value;
    }

    /// <summary>The visual effect that starts at the chosen step.</summary>
    public MarkChoice? SelectedEffect
    {
        get => MarkSet.SelectedEffect;
        set => MarkSet.SelectedEffect = value;
    }

    /// <summary>The class looks of the game, after no look at all.</summary>
    public IReadOnlyList<LookChoice> Looks => Outfit.Looks;

    /// <summary>The items that show on a character.</summary>
    public IReadOnlyList<WearChoice> Wearables => Outfit.Wearables;

    /// <summary>The look the preview starts from.</summary>
    public LookChoice? SelectedLook
    {
        get => Outfit.SelectedLook;
        set => Outfit.SelectedLook = value;
    }

    /// <summary>What the preview draws.</summary>
    public IReadOnlyList<PreviewLayer> Layers => Outfit.Layers;

    /// <summary>What does not fit, one sentence each.</summary>
    public IReadOnlyList<string> Report => Outfit.Report;

    /// <summary>The maps to stand on.</summary>
    public IReadOnlyList<MapPick> MapPicks => Preview.MapPicks;

    /// <summary>The character on the chosen map.</summary>
    public AnimationMapPreview MapPreview => Preview.MapPreview;

    /// <summary>Whether the map shows.</summary>
    public bool ShowOnMap
    {
        get => Preview.ShowOnMap;
        set => Preview.ShowOnMap = value;
    }

    /// <summary>The map the character stands on.</summary>
    public MapPick? SelectedMap
    {
        get => Preview.SelectedMap;
        set => Preview.SelectedMap = value;
    }

    /// <summary>Moves the preview by one beat of the game clock, if it is playing.</summary>
    public void Advance() => Preview.Advance();

    /// <summary>Puts the picture at a place on the sheet into the chosen step.</summary>
    /// <param name="x">Pixels from the left of the image.</param>
    /// <param name="y">Pixels from the top of the image.</param>
    public void PickPicture(int x, int y) => ClipEditor.PickPicture(x, y);

    /// <summary>Puts the chosen place on the chosen picture.</summary>
    /// <param name="x">Pixels from the left of the picture.</param>
    /// <param name="y">Pixels from the top of the picture.</param>
    public void PlacePoint(int x, int y) => ClipEditor.PlacePoint(x, y);

    /// <summary>Shows a sheet that was just made, and what was made up for it.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="notes">What the maker should know.</param>
    public void Choose(AssetId sheet, IReadOnlyList<string> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (Cutter.Sheets.FirstOrDefault(entry => entry.Id == sheet) is { } entry)
        {
            SelectedSheet = entry;
            SetStatus(string.Join(' ', [$"Made {entry.Name}. Its animations are ready.", .. notes]));
        }
    }

    /// <summary>Follows a newly opened game.</summary>
    public void AttachSession(IProjectSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        DetachSession();
        Session = session;
        Session.StateChanged += OnSessionStateChanged;
        Reload();
    }

    /// <summary>Forgets the game.</summary>
    public void DetachSession()
    {
        Session?.StateChanged -= OnSessionStateChanged;
        Session = null;

        Assets = AssetCatalog.Empty;
        TileSize = 32;
        Preview.ShowMaps(null);
        Outfit.Clear();
        MarkSet.Clear();
        ClipEditor.Clear();
        Cutter.Clear();
        Preview.Clear();
        Preview.Show();
        Cutter.RefreshCanCut();
    }

    internal void SetStatus(string status) => Status = status;

    internal void RaiseEditStaged() => EditStaged?.Invoke(this, EventArgs.Empty);

    internal void ApplyEdit(WorkspaceEdit edit, string status)
    {
        if (Session is null)
        {
            return;
        }

        Status = status;
        Session.Apply(edit);
        EditStaged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        if (Session is null || !Session.TryGetDraftSnapshot(out var draft))
        {
            return;
        }

        Assets = draft.Assets;
        TileSize = draft.Rules.TileSize;
        var previousSheet = Cutter.SelectedSheet?.Id;
        Outfit.ShowWearables(draft.Definitions, draft.Localization);
        MarkSet.ShowMarkChoices(draft);
        Preview.ShowMaps(draft);
        Cutter.Reload(Assets.Items, previousSheet);
        Preview.Show();
        Cutter.RefreshCanCut();
    }

    private void OnHelperChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null)
        {
            OnPropertyChanged(e.PropertyName);
        }
    }
}
