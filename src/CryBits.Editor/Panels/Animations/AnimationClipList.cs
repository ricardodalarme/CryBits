using System.Collections.ObjectModel;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The animations of the chosen sheet: which one is edited, its name and whether it repeats.</summary>
public sealed class AnimationClipList : ViewModelBase
{
    private readonly AnimationsViewModel _owner;
    private readonly ObservableCollection<string> _clips = [];
    private string? _clip;
    private bool _reloading;

    internal AnimationClipList(AnimationsViewModel owner)
    {
        _owner = owner;
        AddClipCommand = new AsyncRelayCommand(
            AddClipAsync,
            () => Shown?.SpriteSheet is not null,
            exception => _owner.SetStatus(exception.Message)
        );
        RenameClipCommand = new AsyncRelayCommand(
            RenameClipAsync,
            () => SelectedClip is not (null or "idle"),
            exception => _owner.SetStatus(exception.Message)
        );
        DeleteClipCommand = new RelayCommand(DeleteClip, () => SelectedClip is not (null or "idle"));
    }

    /// <summary>The animations of the chosen sheet.</summary>
    public IReadOnlyList<string> Clips => _clips;

    /// <summary>The animation being watched.</summary>
    public string? SelectedClip
    {
        get => _clip;
        set
        {
            if (!_owner.Reloading && !_reloading && value is not null && SetProperty(ref _clip, value))
            {
                _owner.Preview.Tick = 0;
                _owner.Timeline.Show();
                RaiseStates();
            }
        }
    }

    /// <summary>Whether the chosen animation starts over after its last step.</summary>
    public bool Repeats
    {
        get => CurrentClip()?.Loop ?? false;
        set
        {
            if (!_owner.Reloading && CurrentClip() is { } current && current.Loop != value)
            {
                Change(clip => clip with { Loop = value }, value ? "Repeats." : "Plays once.");
            }
        }
    }

    /// <summary>What the game does with the chosen animation.</summary>
    public string Hint =>
        SelectedClip switch
        {
            "idle" => "Plays while standing. Every sheet has it.",
            "walk" or "run" => "Steps with the distance covered, so in the game its times are not used.",
            "attack" or "cast" or "hurt" or "death" => "The game plays it by this name.",
            null => string.Empty,
            _ => $"A player starts it by typing /{SelectedClip} in the chat. It ends when they walk.",
        };

    /// <summary>Opens a dialog to add an animation.</summary>
    public AsyncRelayCommand AddClipCommand { get; }

    /// <summary>Opens a dialog to rename the chosen animation.</summary>
    public AsyncRelayCommand RenameClipCommand { get; }

    /// <summary>Deletes the chosen animation.</summary>
    public RelayCommand DeleteClipCommand { get; }

    private AssetDescriptor? Shown => _owner.Preview.Shown;

    internal SheetClip? CurrentClip() =>
        Shown?.SpriteSheet is null || SelectedClip is null
            ? null
            : SheetPatterns.Read(Shown).FirstOrDefault(clip => clip.Name == SelectedClip);

    internal void Change(Func<SheetClip, SheetClip> change, string said)
    {
        if (Shown?.SpriteSheet is null || SelectedClip is not { } name)
        {
            return;
        }

        Write([.. SheetPatterns.Read(Shown).Select(clip => clip.Name == name ? change(clip) : clip)], said);
    }

    internal void Write(IReadOnlyList<SheetClip> clips, string said)
    {
        if (_owner.EditedSheet() is not { } asset)
        {
            return;
        }

        var cut = SheetPatterns.Build(clips, asset.SpriteSheet?.Anchors ?? default);
        _owner.ApplyEdit(new SetSheetAnimationsEdit(asset.Id, cut.Frames, cut.Sheet, asset.PivotX, asset.PivotY), said);
    }

    internal void Show(IReadOnlyList<string> names)
    {
        var previous = _clip;
        if (!names.SequenceEqual(_clips))
        {
            _reloading = true;
            _clips.Clear();
            foreach (var name in names)
            {
                _clips.Add(name);
            }

            _reloading = false;
        }

        // A refilled box has dropped its choice. Saying "none" first makes it take the same name again.
        _clip = null;
        OnPropertyChanged(nameof(SelectedClip));
        _clip =
            previous is not null && names.Contains(previous) ? previous
            : names.Contains("walk") ? "walk"
            : names.Count > 0 ? names[0]
            : null;
        OnPropertyChanged(nameof(SelectedClip));
        RaiseStates();
    }

    internal void Clear()
    {
        _clip = null;
        _reloading = true;
        _clips.Clear();
        _reloading = false;
        OnPropertyChanged(nameof(SelectedClip));
    }

    internal void RaiseStates()
    {
        AddClipCommand.RaiseCanExecuteChanged();
        RenameClipCommand.RaiseCanExecuteChanged();
        DeleteClipCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(Repeats));
        OnPropertyChanged(nameof(Hint));
    }

    /// <summary>Adds an animation with the given name.</summary>
    /// <param name="value">The name to add.</param>
    /// <returns><see langword="true"/> when the animation was added.</returns>
    public bool AddClip(string value)
    {
        if (Shown is not { SpriteSheet: not null } shown)
        {
            return false;
        }

        if (NameError(value, null) is { } error)
        {
            _owner.SetStatus(error);
            return false;
        }

        var name = value.Trim().ToLowerInvariant();
        var clips = SheetPatterns.Read(shown).ToList();
        var idle = clips.First(static clip => clip.Name == "idle");
        clips.Add(
            idle with
            {
                Name = name,
                Loop = name is not ("attack" or "cast" or "hurt" or "death"),
                Next = null,
                Marks = default,
            }
        );
        _clip = name;
        _owner.Timeline.Restart();
        Write(clips, $"Added {name}. Press Add step, then click its pictures on the sheet.");
        return true;
    }

    /// <summary>Renames the chosen animation.</summary>
    /// <param name="value">The new name.</param>
    /// <returns><see langword="true"/> when the animation was renamed.</returns>
    public bool RenameClip(string value)
    {
        if (Shown is not { SpriteSheet: not null } shown || SelectedClip is not { } old || old == "idle")
        {
            return false;
        }

        if (NameError(value, old) is { } error)
        {
            _owner.SetStatus(error);
            return false;
        }

        var name = value.Trim().ToLowerInvariant();
        if (name == old)
        {
            return true;
        }

        List<SheetClip> clips =
        [
            .. SheetPatterns
                .Read(shown)
                .Select(clip => clip.Next == old ? clip with { Next = name } : clip)
                .Select(clip => clip.Name == old ? clip with { Name = name } : clip),
        ];
        _clip = name;
        Write(clips, $"Renamed {old} to {name}.");
        return true;
    }

    private string? NameError(string value, string? replacing)
    {
        var name = value.Trim().ToLowerInvariant();
        if (name.Length == 0)
        {
            return "Type an animation name.";
        }

        // A player starts an animation by typing its name in the chat.
        if (name.Any(static letter => !char.IsAsciiLetterOrDigit(letter) && letter is not ('-' or '_')))
        {
            return "Name an animation with letters, digits, - or _, without spaces.";
        }

        if (!_clips.Contains(name) || name == replacing)
        {
            return null;
        }

        return $"There is already an animation called {name}.";
    }

    private async Task AddClipAsync()
    {
        if (_owner.Dialogs is not { } dialogs)
        {
            _owner.SetStatus("The editor could not open the Add animation dialog.");
            return;
        }

        var dialog = new TextPromptDialog(value => NameError(value, null))
        {
            Title = "Add animation",
            PrimaryText = "Add",
            Label = "Animation name",
            AutomationName = "Animation name",
            Placeholder = "attack, cast, sit",
        };
        if (await dialogs.ShowAsync(dialog).ConfigureAwait(true) is { } name)
        {
            AddClip(name);
        }
    }

    private async Task RenameClipAsync()
    {
        if (SelectedClip is not { } current)
        {
            return;
        }

        if (_owner.Dialogs is not { } dialogs)
        {
            _owner.SetStatus("The editor could not open the Rename animation dialog.");
            return;
        }

        var dialog = new TextPromptDialog(value => NameError(value, current))
        {
            Title = "Rename animation",
            PrimaryText = "Rename",
            Label = "Animation name",
            AutomationName = "Animation name",
            Placeholder = "attack, cast, sit",
            Value = current,
        };
        if (await dialogs.ShowAsync(dialog).ConfigureAwait(true) is { } name)
        {
            RenameClip(name);
        }
    }

    private void DeleteClip()
    {
        if (Shown?.SpriteSheet is null || SelectedClip is not { } name || name == "idle")
        {
            return;
        }

        Write([.. SheetPatterns.Read(Shown).Where(clip => clip.Name != name)], $"Deleted {name}. Undo brings it back.");
    }
}
