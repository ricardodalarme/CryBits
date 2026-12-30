using CryBits.Content.Catalogs;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>One read-only part of the right panel.</summary>
internal abstract class SidePanelViewModel : ViewModelBase, IDisposable
{
    public bool IsVisible
    {
        get;
        protected set => SetProperty(ref field, value);
    } = true;

    /// <summary>Brings the panel up to the definition, or empties it for <see langword="null"/>.</summary>
    public abstract void Refresh(object? definition, ContentSnapshot draft);

    public virtual void Dispose() { }
}
