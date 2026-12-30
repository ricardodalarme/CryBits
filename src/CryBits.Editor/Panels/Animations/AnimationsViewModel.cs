using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Panels.Animations;

/// <summary>Cuts character sheets into animations and plays them.</summary>
/// <remarks>
/// Choosing a sheet or a pattern changes nothing: only <see cref="AnimationSheetCutter.CutCommand"/> edits
/// the game. Each part of the screen has its own class and view; this one holds what they share.
/// </remarks>
public sealed class AnimationsViewModel : EditorModuleViewModel, IDisposable
{
    /// <summary>Creates the module.</summary>
    public AnimationsViewModel(IProjectSession session, EditorAssetImageSource images)
        : base("animations", "Animations", "Cut character sheets into animations and watch them.")
    {
        Session = session;
        Images = images;
        Cutter = new AnimationSheetCutter(this, images);
        ClipList = new AnimationClipList(this);
        Timeline = new AnimationTimeline(this);
        Marks = new AnimationMarkEditor(this);
        Anchors = new AnimationAnchorEditor(this);
        Wardrobe = new AnimationWardrobe(this);
        Preview = new AnimationPreview(this, images);
        AddSheetCommand = new AsyncRelayCommand(
            () => AddSheet?.Invoke() ?? Task.CompletedTask,
            onFault: exception => Status = exception.Message
        );
        Session.StateChanged += OnSessionStateChanged;
        Reload();
    }

    /// <summary>Puts the chosen files together into a sheet of the open game.</summary>
    public Func<IReadOnlyList<string>, Task>? ImportPictures { get; init; }

    /// <summary>Asks for character sheets and adds them to the game.</summary>
    public Func<Task>? AddSheet { get; init; }

    /// <summary>Runs <see cref="AddSheet"/>.</summary>
    public AsyncRelayCommand AddSheetCommand { get; }

    /// <summary>The character sheets and how they are cut.</summary>
    public AnimationSheetCutter Cutter { get; }

    /// <summary>The animations of the chosen sheet.</summary>
    public AnimationClipList ClipList { get; }

    /// <summary>The steps of the chosen animation.</summary>
    public AnimationTimeline Timeline { get; }

    /// <summary>What happens at the chosen step and after the animation.</summary>
    public AnimationMarkEditor Marks { get; }

    /// <summary>Where the hand and head are.</summary>
    public AnimationAnchorEditor Anchors { get; }

    /// <summary>What the preview wears.</summary>
    public AnimationWardrobe Wardrobe { get; }

    /// <summary>The animation playing.</summary>
    public AnimationPreview Preview { get; }

    /// <summary>The name above the editing area.</summary>
    public string Heading => ClipList.SelectedClip ?? "No animation";

    /// <summary>The sheet, what it holds and whether it is cut, below <see cref="Heading"/>.</summary>
    public string Caption => Cutter.SelectedSheet is { } sheet ? $"{sheet.Name} · {Preview.Summary}" : Preview.Summary;

    internal IProjectSession Session { get; private set; }

    internal EditorAssetImageSource Images { get; }

    internal PictureCache Pictures { get; } = new();

    internal AssetCatalog Assets { get; private set; } = AssetCatalog.Empty;

    internal int TileSize { get; private set; } = 32;

    internal bool Reloading { get; set; }

    /// <summary>Shows a sheet that was just made, and what was made up for it.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="notes">What the maker should know.</param>
    public void Choose(AssetId sheet, IReadOnlyList<string> notes)
    {
        if (Cutter.Sheets.FirstOrDefault(entry => entry.Id == sheet) is { } entry)
        {
            Cutter.SelectedSheet = entry;
            SetStatus(string.Join(' ', [$"Made {entry.Name}. Its animations are ready.", .. notes]));
        }
    }

    /// <inheritdoc />
    public override void AttachSession(IProjectSession session)
    {
        Session.StateChanged -= OnSessionStateChanged;
        Forget();
        Session = session;
        Session.StateChanged += OnSessionStateChanged;
        Reload();
    }

    // What was shown of the game read before must not stay chosen for the one read now.
    private void Forget()
    {
        Assets = AssetCatalog.Empty;
        TileSize = 32;
        Preview.ShowMaps(null);
        Wardrobe.Clear();
        Marks.Clear();
        ClipList.Clear();
        Timeline.Clear();
        Cutter.Clear();
        Preview.Clear();
        Preview.Show();
        Cutter.RefreshCanCut();
        RaiseHeading();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Session.StateChanged -= OnSessionStateChanged;
        Pictures.Dispose();
    }

    internal AssetDescriptor? EditedSheet() =>
        Cutter.SelectedSheet is { } entry && Assets.TryGet(entry.Id, out var asset) ? asset : null;

    internal void RaiseHeading()
    {
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(Caption));
    }

    internal void SetStatus(string status) => Status = status;

    internal void ApplyEdit(WorkspaceEdit edit, string status)
    {
        Status = status;
        Session.Apply(edit);
        RaiseEditStaged();
    }

    private void OnSessionStateChanged(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        if (!Session.TryGetDraftSnapshot(out var draft))
        {
            return;
        }

        Assets = draft.Assets;
        TileSize = draft.Rules.TileSize;
        var previousSheet = Cutter.SelectedSheet?.Id;
        Wardrobe.ShowWearables(draft.Definitions, draft.Localization);
        Marks.ShowMarkChoices(draft);
        Preview.ShowMaps(draft);
        Cutter.Reload(Assets.Items, previousSheet);
        Preview.Show();
        Cutter.RefreshCanCut();
    }
}
