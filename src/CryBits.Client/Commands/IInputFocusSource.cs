namespace CryBits.Client.Runtime.Input;

/// <summary>
/// Whether a user-interface surface currently owns the input focus.
/// </summary>
/// <remarks>
/// <para>
/// The host supplies this source; it is whatever the UI toolkit can answer cheaply on every frame. The
/// router only reads it, so the client runtime never takes a dependency on a specific UI toolkit.
/// </para>
/// <para>
/// The contract is deliberately narrow: focused means "the UI owns the keyboard and mouse". While it is
/// true, the router suppresses every gameplay input, because a click that closes a dialog must not also
/// swing a sword.
/// </para>
/// </remarks>
public interface IInputFocusSource
{
    /// <summary>Returns whether a UI surface owns the input focus.</summary>
    bool IsUiFocused { get; }
}

/// <summary>
/// A trivial mutable focus source, for hosts without a dialog stack and for tests.
/// </summary>
/// <remarks>
/// It exists so a headless host, an offline mode, and a test can drive the suppression contract without
/// a UI. A real host replaces it with an adapter over its own focus manager.
/// </remarks>
public sealed class MutableUiFocusSource : IInputFocusSource
{
    /// <summary>Creates a source with no focus owner.</summary>
    public MutableUiFocusSource()
    {
    }

    /// <summary>Creates a source with an initial focus state.</summary>
    /// <param name="focused">Whether a UI surface starts focused.</param>
    public MutableUiFocusSource(bool focused) => IsUiFocused = focused;

    /// <inheritdoc />
    public bool IsUiFocused { get; set; }
}
