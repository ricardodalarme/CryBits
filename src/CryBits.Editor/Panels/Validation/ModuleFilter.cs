namespace CryBits.Editor.Panels.Validation;

/// <summary>Whether the problems of one module are shown.</summary>
public sealed class ModuleFilter : ViewModelBase
{
    private readonly Action _changed;

    internal ModuleFilter(string title, Action changed)
    {
        Title = title;
        _changed = changed;
    }

    /// <summary>The module.</summary>
    public string Title { get; }

    /// <summary>The automation name of the box.</summary>
    public string BoxName => $"Show {Title}";

    /// <summary>How many problems the module has.</summary>
    public int Count
    {
        get;
        internal set => SetProperty(ref field, value);
    }

    /// <summary>Whether its problems are listed.</summary>
    public bool IsShown
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _changed();
            }
        }
    } = true;
}
