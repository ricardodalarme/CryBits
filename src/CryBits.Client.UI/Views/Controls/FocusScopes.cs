using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CryBits.Client.UI.ViewModels;

namespace CryBits.Client.UI.Views.Controls;

/// <summary>
/// Reports whether a text input inside a top level owns the keyboard.
/// </summary>
/// <remarks>
/// <para>
/// The scope listens to the routed focus events of the top level rather than to one control, so the chat box,
/// a future search field, and any dialog input all suppress gameplay input through the same coordinator
/// (ADR-041). It reports only text inputs; a focused button must not suppress the game.
/// </para>
/// <para>
/// The scope is detached with the view, so a closed screen cannot leave the router permanently suppressed.
/// </para>
/// </remarks>
public sealed class InputFocusScope : IDisposable
{
    private readonly TopLevel _topLevel;
    private readonly IUiFocusCoordinator _focus;
    private bool _disposed;

    private InputFocusScope(TopLevel topLevel, IUiFocusCoordinator focus)
    {
        _topLevel = topLevel;
        _focus = focus;
    }

    /// <summary>Attaches the scope to the top level that owns a control.</summary>
    /// <param name="owner">The control whose top level is tracked.</param>
    /// <param name="focus">The coordinator to report to.</param>
    /// <returns>The scope, or <see langword="null"/> when the control is not attached to a top level.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static InputFocusScope? Attach(Control owner, IUiFocusCoordinator focus)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(focus);

        if (TopLevel.GetTopLevel(owner) is not { } topLevel)
        {
            return null;
        }

        var scope = new InputFocusScope(topLevel, focus);
        topLevel.AddHandler(InputElement.GotFocusEvent, scope.OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        topLevel.AddHandler(InputElement.LostFocusEvent, scope.OnLostFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        return scope;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _topLevel.RemoveHandler(InputElement.GotFocusEvent, OnGotFocus);
        _topLevel.RemoveHandler(InputElement.LostFocusEvent, OnLostFocus);
        _focus.SetTextInputFocused(false);
    }

    private void OnGotFocus(object? sender, FocusChangedEventArgs e) =>
        _focus.SetTextInputFocused(e.Source is TextBox);

    private void OnLostFocus(object? sender, FocusChangedEventArgs e) =>
        // Focus may already have moved to another text input; report the destination, not the source.
        _focus.SetTextInputFocused(_topLevel.FocusManager?.GetFocusedElement() is TextBox);
}

/// <summary>
/// Traps keyboard focus inside a modal and restores the previous focus on release.
/// </summary>
/// <remarks>
/// <para>
/// The trap does two things a modal must do and one a view model cannot: it cycles Tab inside the modal
/// container, and it remembers the element that had focus before the modal opened so closing the modal puts
/// the player back where they were. The modal's input suppression is separate — the game screen takes a
/// modal lease on <see cref="IUiFocusCoordinator"/>, which the runtime router reads.
/// </para>
/// <para>
/// The trap is a scope, not a control: the game view opens it when the overlay becomes visible and disposes
/// it when the overlay closes, so there is exactly one trap per modal.
/// </para>
/// </remarks>
public sealed class ModalFocusScope : IDisposable
{
    private readonly TopLevel _topLevel;
    private readonly Control _container;
    private readonly KeyboardNavigationMode _previousMode;
    private readonly InputElement? _previousFocus;
    private bool _disposed;

    private ModalFocusScope(TopLevel topLevel, Control container)
    {
        _topLevel = topLevel;
        _container = container;
        _previousMode = KeyboardNavigation.GetTabNavigation(container);
        _previousFocus = topLevel.FocusManager?.GetFocusedElement() as InputElement;
    }

    /// <summary>Traps focus inside a modal container.</summary>
    /// <param name="container">The modal container.</param>
    /// <returns>The scope, or <see langword="null"/> when the container is not attached to a top level.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="container"/> is <see langword="null"/>.</exception>
    public static ModalFocusScope? Trap(Control container)
    {
        ArgumentNullException.ThrowIfNull(container);

        if (TopLevel.GetTopLevel(container) is not { } topLevel)
        {
            return null;
        }

        var scope = new ModalFocusScope(topLevel, container);
        KeyboardNavigation.SetTabNavigation(container, KeyboardNavigationMode.Cycle);

        if (FindFirstFocusable(container) is { } first)
        {
            first.Focus();
        }

        return scope;
    }

    /// <summary>Returns whether the container currently cycles Tab navigation.</summary>
    public bool IsTrapped => !_disposed
        && KeyboardNavigation.GetTabNavigation(_container) == KeyboardNavigationMode.Cycle;

    /// <summary>Returns the element that had focus before the trap opened.</summary>
    public InputElement? PreviousFocus => _previousFocus;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        KeyboardNavigation.SetTabNavigation(_container, _previousMode);

        if (_previousFocus is { } previous && previous.IsEffectivelyVisible && previous.Focusable)
        {
            previous.Focus();
        }
    }

    private static Control? FindFirstFocusable(Visual root)
    {
        foreach (Visual child in root.GetVisualChildren())
        {
            if (child is Control { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true } control)
            {
                return control;
            }

            if (FindFirstFocusable(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
