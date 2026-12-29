using System.Collections.ObjectModel;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Panels.Animations;

/// <summary>A sound, effect or animation a box offers.</summary>
/// <param name="Id">The sound or effect; empty for the first choice.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record MarkChoice(Guid Id, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>What follows an animation and what happens at its steps.</summary>
public sealed class AnimationMarkEditor : ViewModelBase
{
    private const string Nothing = "Nothing";

    private readonly AnimationsViewModel _owner;
    private readonly ObservableCollection<string> _nextChoices = [Nothing];
    private readonly ObservableCollection<MarkChoice> _sounds = [];
    private readonly ObservableCollection<MarkChoice> _effects = [];
    private bool _nextDropped;

    internal AnimationMarkEditor(AnimationsViewModel owner)
    {
        _owner = owner;
    }

    /// <summary>The animations that can follow the chosen one.</summary>
    public IReadOnlyList<string> NextChoices => _nextChoices;

    /// <summary>The sounds a step can play.</summary>
    public IReadOnlyList<MarkChoice> Sounds => _sounds;

    /// <summary>The visual effects a step can start.</summary>
    public IReadOnlyList<MarkChoice> Effects => _effects;

    /// <summary>The animation that follows the chosen one.</summary>
    public string? SelectedNext
    {
        get => _nextDropped ? null : Clip()?.Next ?? Nothing;
        set
        {
            var next = value == Nothing ? null : value;
            if (!_owner.Reloading && value is not null && Clip() is { } current && current.Next != next)
            {
                _owner.ClipEditor.ChangeClip(
                    clip => clip with { Next = next },
                    next is null ? "Nothing follows." : $"Goes on with {next}."
                );
            }
        }
    }

    /// <summary>Whether something can follow: an animation that repeats never ends.</summary>
    public bool CanHaveNext => Clip() is { Loop: false };

    /// <summary>Whether the blow lands at the chosen step.</summary>
    public bool HitHere
    {
        get => MarkAt(AnimationMarkKind.Hit) is not null;
        set => Mark(AnimationMarkKind.Hit, value ? Guid.Empty : null);
    }

    /// <summary>Whether a sound plays at the chosen step.</summary>
    public bool SoundHere
    {
        get => MarkAt(AnimationMarkKind.Sound) is not null;
        set => Mark(AnimationMarkKind.Sound, value ? MarkAt(AnimationMarkKind.Sound)?.Reference ?? Guid.Empty : null);
    }

    /// <summary>Which sound plays at the chosen step.</summary>
    public MarkChoice? SelectedSound
    {
        get =>
            _sounds.FirstOrDefault(choice => choice.Id == (MarkAt(AnimationMarkKind.Sound)?.Reference ?? Guid.Empty));
        set
        {
            if (value is not null && SoundHere)
            {
                Mark(AnimationMarkKind.Sound, value.Id);
            }
        }
    }

    /// <summary>The visual effect that starts at the chosen step.</summary>
    public MarkChoice? SelectedEffect
    {
        get =>
            _effects.FirstOrDefault(choice => choice.Id == (MarkAt(AnimationMarkKind.Effect)?.Reference ?? Guid.Empty));
        set
        {
            if (value is not null)
            {
                Mark(AnimationMarkKind.Effect, value.Id == Guid.Empty ? null : value.Id);
            }
        }
    }

    internal static string MarkText(SheetClip clip, int step)
    {
        if (clip.Marks.IsDefault)
        {
            return string.Empty;
        }

        return string.Join(
            ", ",
            clip.Marks.Where(mark => mark.Step == step)
                .OrderBy(static mark => mark.Kind)
                .Select(static mark => mark.Kind.ToString().ToLowerInvariant())
        );
    }

    internal void ShowMarkChoices(ContentSnapshot draft)
    {
        var was = _owner.Reloading;
        _owner.Reloading = true;
        Refill(
            _sounds,
            [
                new MarkChoice(Guid.Empty, "The map's step sound"),
                .. draft
                    .Assets.Items.Where(static asset => asset.Kind == AssetKind.Sound)
                    .Select(asset => new MarkChoice(
                        asset.Id.Value,
                        Path.GetFileName(_owner.Images.FileOf(asset.Id)) ?? asset.Id.Value.ToString("D")
                    ))
                    .OrderBy(static choice => choice.Name, StringComparer.OrdinalIgnoreCase),
            ]
        );
        Refill(
            _effects,
            [
                new MarkChoice(Guid.Empty, "No effect"),
                .. draft
                    .Definitions.VisualEffects.Items.Select(effect => new MarkChoice(
                        effect.Id.Value,
                        DefinitionLabel.For(effect.Id.Value, effect.Name, draft.Localization)
                    ))
                    .OrderBy(static choice => choice.Name, StringComparer.OrdinalIgnoreCase),
            ]
        );
        _owner.Reloading = was;
    }

    internal void ShowNextChoices()
    {
        string[] choices = [Nothing, .. _owner.ClipEditor.Clips.Where(name => name != _owner.ClipEditor.SelectedClip)];
        if (!choices.SequenceEqual(_nextChoices))
        {
            _nextChoices.Clear();
            foreach (var choice in choices)
            {
                _nextChoices.Add(choice);
            }
        }
    }

    internal void RaiseMarkStates()
    {
        // A refilled box has dropped its choice. Saying "none" first makes it take the same name again.
        _nextDropped = true;
        OnPropertyChanged(nameof(SelectedNext));
        _nextDropped = false;
        OnPropertyChanged(nameof(SelectedNext));
        OnPropertyChanged(nameof(CanHaveNext));
        OnPropertyChanged(nameof(HitHere));
        OnPropertyChanged(nameof(SoundHere));
        OnPropertyChanged(nameof(SelectedSound));
        OnPropertyChanged(nameof(SelectedEffect));
        _owner.ClipEditor.RaiseAnchorStatesPublic();
    }

    internal void Clear()
    {
        _sounds.Clear();
        _effects.Clear();
        _nextChoices.Clear();
        _nextChoices.Add(Nothing);
    }

    private SheetClip? Clip() => _owner.ClipEditor.CurrentClip();

    private AnimationMark? MarkAt(AnimationMarkKind kind)
    {
        if (Clip() is { Marks: { IsDefault: false } marks })
        {
            foreach (var mark in marks)
            {
                if (mark.Step == _owner.ClipEditor.StepIndex && mark.Kind == kind)
                {
                    return mark;
                }
            }
        }

        return null;
    }

    // One mark of each kind per step; no reference takes it away.
    private void Mark(AnimationMarkKind kind, Guid? reference)
    {
        if (_owner.Reloading || Clip() is null || MarkAt(kind)?.Reference == reference)
        {
            return;
        }

        var step = _owner.ClipEditor.StepIndex;
        _owner.ClipEditor.ChangeClip(
            clip =>
                clip with
                {
                    Marks =
                    [
                        .. (clip.Marks.IsDefault ? [] : clip.Marks).Where(mark =>
                            mark.Step != step || mark.Kind != kind
                        ),
                        .. reference is { } id ? [new AnimationMark(step, kind, id)] : Array.Empty<AnimationMark>(),
                    ],
                },
            FormattableString.Invariant($"Step {step + 1} changed.")
        );
    }

    private static void Refill(ObservableCollection<MarkChoice> into, IReadOnlyList<MarkChoice> choices)
    {
        if (into.SequenceEqual(choices))
        {
            return;
        }

        into.Clear();
        foreach (var choice in choices)
        {
            into.Add(choice);
        }
    }
}
