using CryBits.Content.Catalogs;
using CryBits.Editor.Panels.Definitions.Side;
using CryBits.Editor.Rendering;
using CryBits.Editor.Skia;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Text;

namespace CryBits.Editor.Panels.Previews;

/// <summary>A picture in the right panel, drawn with the draw list the game draws with.</summary>
internal abstract class ScenePanelViewModel(EditorAssetImageSource images) : SidePanelViewModel, IMapCanvasSource
{
    public event EventHandler? FrameInvalidated;

    public SkiaMapRenderer Renderer =>
        field ??= new SkiaMapRenderer(new SkiaImageCache(images, new SkiaImageFactory()), FontAtlasCatalog.Empty);

    public abstract string Title { get; }

    /// <summary>A line under the picture saying what is in it.</summary>
    public string Caption
    {
        get;
        protected set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Whether it changes with time.</summary>
    public virtual bool IsAnimated => true;

    /// <summary>The seconds shown, since the last change.</summary>
    public double Seconds { get; private set; }

    protected ContentSnapshot? Game { get; private set; }

    public override void Refresh(object? definition, ContentSnapshot draft)
    {
        Game = draft;
        Seconds = 0;
        IsVisible = Show(definition, draft);
        Invalidate();
    }

    /// <summary>Moves the picture on.</summary>
    /// <param name="seconds">Time since the last call.</param>
    public void Advance(double seconds)
    {
        if (IsVisible && IsAnimated)
        {
            Seconds += Math.Max(0, seconds);
            Invalidate();
        }
    }

    public MapCanvasFrame? BuildFrame(int width, int height)
    {
        if (!IsVisible || Game is null || width <= 0 || height <= 0)
        {
            return null;
        }

        return Draw(width, height) is var (list, camera) ? new MapCanvasFrame(list, camera, Game.Revision, []) : null;
    }

    public void SelectTile(int screenX, int screenY) { }

    public bool ApplyToolAt(int screenX, int screenY, bool beginStroke) => false;

    public void PanByScreen(int deltaX, int deltaY) { }

    public void ZoomAt(int screenX, int screenY, int direction) { }

    /// <summary>Takes up a definition; says whether there is something to show.</summary>
    protected abstract bool Show(object? definition, ContentSnapshot draft);

    protected abstract (DrawList List, CameraView Camera)? Draw(int width, int height);

    private void Invalidate() => FrameInvalidated?.Invoke(this, EventArgs.Empty);
}
