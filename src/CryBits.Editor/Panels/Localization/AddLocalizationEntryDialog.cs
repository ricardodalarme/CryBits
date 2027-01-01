using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Localization;

/// <summary>The answer of the Add key dialog.</summary>
public sealed record LocalizationEntryRequest(string Key, string Value);

/// <summary>The key and text of a new localization entry.</summary>
public sealed class AddLocalizationEntryDialog : EditorDialog<LocalizationEntryRequest?>
{
    private readonly Func<string, string?> _validateKey;

    /// <summary>Creates the dialog.</summary>
    /// <param name="validateKey">Returns a message when the key cannot be added.</param>
    public AddLocalizationEntryDialog(Func<string, string?> validateKey)
    {
        ArgumentNullException.ThrowIfNull(validateKey);
        _validateKey = validateKey;
    }

    /// <summary>The key of the entry.</summary>
    public string Key
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                ValidateKey();
            }
        }
    } = string.Empty;

    /// <summary>The text of the entry.</summary>
    public string Value
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Why the key is not accepted, or empty.</summary>
    public string Error
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    } = string.Empty;

    /// <summary>Whether a validation message is shown.</summary>
    public bool HasError => Error.Length > 0;

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => Key.Trim().Length > 0 && Error.Length == 0;

    /// <inheritdoc />
    public override LocalizationEntryRequest? Cancelled => null;

    /// <inheritdoc />
    public override LocalizationEntryRequest? Accepted => CanAccept ? new(Key.Trim(), Value) : null;

    private void ValidateKey()
    {
        Error = _validateKey(Key.Trim()) ?? string.Empty;
        OnPropertyChanged(nameof(CanAccept));
    }
}
