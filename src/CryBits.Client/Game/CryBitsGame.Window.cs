using CryBits.Client.Script;
using CryBits.Client.Settings;
using Gum;
using Gum.Wireframe;
using Microsoft.Xna.Framework;

namespace CryBits.Client.Game;

/// <summary>Scripted input, the interface scale and losing the focus.</summary>
internal sealed partial class CryBitsGame : IScriptTarget
{
    private readonly ScriptPlayer? _script;
    private string? _scriptShot;
    private int _lastCanvasWidth;
    private int _lastCanvasHeight;
    private int _lastInterfaceScale;

    private string? _captureFailure;

    /// <summary>Why the script or a screenshot failed, or <see langword="null"/>.</summary>
    public string? ScriptFailure => _script?.Failure ?? _captureFailure;

    // Nothing can be drawn into a window of no size, which some systems report while minimised.
    private bool Minimised => Window.ClientBounds.Width <= 0 || Window.ClientBounds.Height <= 0;

    // Keys released while another program has the focus are never seen, so the character stops here.
    protected override void OnDeactivated(object sender, EventArgs args)
    {
        if (_script is null)
        {
            _input?.Stand();
        }

        base.OnDeactivated(sender, args);
    }

    private int InterfaceScale =>
        Display.InterfaceScale(
            GraphicsDevice.Viewport.Width,
            GraphicsDevice.Viewport.Height,
            _screens.Preferences.Current.InterfaceScale
        );

    string IScriptTarget.ScreenName => _interface.ScreenName;

    Point? IScriptTarget.Locate(string name, int? index)
    {
        if (_interface.Find(name, index) is not { } element)
        {
            return null;
        }

        var scale = InterfaceScale;
        return new Point(
            (int)((element.AbsoluteLeft + (element.AbsoluteWidth / 2)) * scale),
            (int)((element.AbsoluteTop + (element.AbsoluteHeight / 2)) * scale)
        );
    }

    string? IScriptTarget.TextOf(string name) => _interface.TextOf(name);

    void IScriptTarget.Screenshot(string path) => _scriptShot = path;

    void IScriptTarget.Resize(int width, int height)
    {
        _graphics.PreferredBackBufferWidth = width;
        _graphics.PreferredBackBufferHeight = height;
        _graphics.ApplyChanges();
        FitInterface();
    }

    private void PlayScript(double seconds)
    {
        _script?.Step(seconds, this);

        // A screenshot asked for by the last lines is written before the window closes.
        if (_script is { Finished: true } && _scriptShot is null)
        {
            Exit();
        }
    }

    private void CaptureForScript()
    {
        if (_scriptShot is { } path)
        {
            _scriptShot = null;
            Capture(path);
        }
    }

    // Whole-number zoom keeps font and frame pixels square at every window size.
    private void FitInterface()
    {
        var viewportWidth = GraphicsDevice.Viewport.Width;
        var viewportHeight = GraphicsDevice.Viewport.Height;
        var scale = Display.InterfaceScale(viewportWidth, viewportHeight, _screens.Preferences.Current.InterfaceScale);
        var canvasWidth = viewportWidth / scale;
        var canvasHeight = viewportHeight / scale;
        GumService.Default.Renderer.Camera.Zoom = scale;
        GraphicalUiElement.CanvasWidth = canvasWidth;
        GraphicalUiElement.CanvasHeight = canvasHeight;
        if (canvasWidth != _lastCanvasWidth || canvasHeight != _lastCanvasHeight || scale != _lastInterfaceScale)
        {
            _lastCanvasWidth = canvasWidth;
            _lastCanvasHeight = canvasHeight;
            _lastInterfaceScale = scale;
            _interface.RefreshLayout();
        }
    }
}
