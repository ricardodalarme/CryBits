using CryBits.Client.Runtime.Input;

namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// Tracks whether a UI surface owns the input focus and exposes it to the runtime's
/// <see cref="InputRouter"/>.
/// </summary>
/// <remarks>
/// <para>
/// The coordinator is the one object the router and the shell share (ADR-041). A text input reports focus
/// changes; a modal reports open/close. While either is active the router returns an empty frame and drops
/// pending one-shots, so a click that closes a dialog cannot also swing a sword.
/// </para>
/// <para>
/// The type has no Avalonia dependency: the focus-tracking control adapter calls it from the visual tree,
/// and a headless test calls it directly through <see cref="IUiFocusCoordinator"/>.
/// </para>
/// </remarks>
public sealed class UiFocusCoordinator : IUiFocusCoordinator
{
    private int _modalDepth;

    /// <inheritdoc />
    public bool IsUiFocused => _modalDepth > 0 || IsTextInputFocused;

    /// <summary>Returns whether a text input currently owns the keyboard.</summary>
    public bool IsTextInputFocused { get; private set; }

    /// <summary>Returns the number of open modals.</summary>
    public int ModalDepth => _modalDepth;

    /// <inheritdoc />
    public void SetTextInputFocused(bool focused) => IsTextInputFocused = focused;

    /// <inheritdoc />
    public IDisposable EnterModal()
    {
        _modalDepth++;
        return new ModalLease(this);
    }

    private void ExitModal()
    {
        if (_modalDepth > 0)
        {
            _modalDepth--;
        }
    }

    private sealed class ModalLease : IDisposable
    {
        private UiFocusCoordinator? _owner;

        internal ModalLease(UiFocusCoordinator owner) => _owner = owner;

        public void Dispose()
        {
            UiFocusCoordinator? owner = _owner;
            if (owner is null)
            {
                return;
            }

            _owner = null;
            owner.ExitModal();
        }
    }
}

/// <summary>
/// The focus contract the game screen and the runtime router share.
/// </summary>
/// <remarks>
/// The interface extends the runtime's narrow <see cref="IInputFocusSource"/>, so the router takes the same
/// object the screens mutate. It adds only the two events a shell can produce: a text input gaining or
/// losing focus, and a modal opening or closing.
/// </remarks>
public interface IUiFocusCoordinator : IInputFocusSource
{
    /// <summary>Returns whether a text input currently owns the keyboard.</summary>
    bool IsTextInputFocused { get; }

    /// <summary>Returns the number of open modals.</summary>
    int ModalDepth { get; }

    /// <summary>Reports a text input gaining or losing the keyboard.</summary>
    /// <param name="focused">Whether a text input is focused.</param>
    void SetTextInputFocused(bool focused);

    /// <summary>Reports a modal opening.</summary>
    /// <returns>A lease that reports the close when disposed.</returns>
    IDisposable EnterModal();
}
