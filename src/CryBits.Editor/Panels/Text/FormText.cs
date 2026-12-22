using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Editor.Panels.Text;

/// <summary>The texts a form shows, and the edits that store what was typed.</summary>
public sealed class FormText
{
    private readonly List<WorkspaceEdit> _edits = [];
    private LocalizationSet _text = LocalizationSet.Empty;

    /// <summary>The text edits of the definition built last, to stage with it.</summary>
    public IReadOnlyList<WorkspaceEdit> Edits => _edits;

    /// <summary>Takes the game's texts and forgets earlier edits.</summary>
    public void Load(LocalizationSet text)
    {
        _text = text;
        _edits.Clear();
    }

    /// <summary>Forgets earlier edits before another build.</summary>
    public void Begin() => _edits.Clear();

    /// <summary>What a key says; empty when there is no key.</summary>
    public string Read(LocalizationKey? key) => key is { } value ? GameText.Read(_text, value) : string.Empty;

    /// <summary>The key to store for a typed text, or <see langword="null"/> when it is empty.</summary>
    public LocalizationKey? Write(LocalizationKey? current, string value, string prefix, string suffix)
    {
        var (key, edit) = GameText.Write(_text, current ?? default, value, prefix, suffix);
        if (edit is not null)
        {
            _edits.Add(edit);
        }

        return key.IsEmpty ? null : key;
    }
}
