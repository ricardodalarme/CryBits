using CryBits.Client.Events;
using CryBits.Client.Interface;

namespace CryBits.Client.Screens;

/// <summary>
/// Something the window list feeds each frame: a window, or a small state two windows share. It declares
/// the names a screen file may bind and reacts to what the server said.
/// </summary>
/// <param name="context">What every window can see.</param>
public abstract class ScreenPart(ScreenContext context)
{
    /// <summary>What every window can see.</summary>
    protected ScreenContext Context { get; } = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary>Adds the names a screen file may bind to this part.</summary>
    /// <param name="bindings">This part's own table; a name another part already declared is refused.</param>
    public virtual void Bind(InterfaceBindings bindings)
    {
    }

    /// <summary>Runs each frame before the server's events are read.</summary>
    public virtual void BeginFrame()
    {
    }

    /// <summary>Reacts to one thing that happened.</summary>
    /// <param name="raised">The event. A refused command arrives through <see cref="OnRefused"/> instead.</param>
    public virtual void OnEvent(in ClientEvent raised)
    {
    }

    /// <summary>Runs each frame after the server's events were read.</summary>
    public virtual void Update()
    {
    }

    /// <summary>The server refused a request. A part that was waiting for it stops and says why.</summary>
    /// <param name="reason">What to tell the player.</param>
    /// <returns><see langword="true"/> when this part was waiting.</returns>
    public virtual bool OnRefused(string reason) => false;

    /// <summary>Resolves a value name the content defines at run time.</summary>
    /// <param name="name">The name the screen uses.</param>
    public virtual Func<string>? DynamicValue(string name) => null;

    /// <summary>Resolves a percent name the content defines at run time.</summary>
    /// <param name="name">The name the screen uses.</param>
    public virtual Func<double>? DynamicPercent(string name) => null;

    /// <summary>Resolves a visibility name the content defines at run time.</summary>
    /// <param name="name">The name the screen uses.</param>
    public virtual Func<bool>? DynamicFlag(string name) => null;

    /// <summary>Resolves an action name the content defines at run time.</summary>
    /// <param name="name">The name the screen uses.</param>
    public virtual Action? DynamicAction(string name) => null;
}
