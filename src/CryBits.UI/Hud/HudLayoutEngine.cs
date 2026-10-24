using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// Scales a document's design surface to one viewport.
/// </summary>
/// <remarks>
/// <para>
/// The engine fits the design surface into the viewport with a uniform scale and centers the result, so
/// a 4:3 window does not stretch the HUD and a 21:9 window does not crop it. Stretched elements fill
/// their parent's resolved rectangle rather than the window, which lets an author build a panel that
/// keeps its proportions while the chat inside it grows with the window.
/// </para>
/// <para>
/// All arithmetic is integer and rounded toward zero once per value: two runs over the same document and
/// viewport produce the same rectangles on every machine, and a golden test can pin them.
/// </para>
/// </remarks>
public static class HudLayoutEngine
{
    /// <summary>Lays out a document for a viewport.</summary>
    /// <param name="document">The document to lay out.</param>
    /// <param name="viewport">The viewport size.</param>
    /// <returns>The resolved layout, or <see cref="HudLayout.Empty"/> for an empty viewport.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// A document with no elements or a non-positive design surface produces an empty layout. Callers
    /// that need the reason validate the document first; layout is not a validator.
    /// </remarks>
    public static HudLayout Layout(HudDocument document, HudViewport viewport)
    {
        ArgumentNullException.ThrowIfNull(document);

        ImmutableArray<HudElement> elements = document.SafeElements;
        if (elements.IsDefaultOrEmpty || viewport.IsEmpty || document.DesignWidth <= 0 || document.DesignHeight <= 0)
        {
            return HudLayout.Empty;
        }

        int scalePermille = Math.Max(
            1,
            Math.Min(
                viewport.Width * 1000 / document.DesignWidth,
                viewport.Height * 1000 / document.DesignHeight));

        var content = new HudBounds(
            (viewport.Width - Scale(document.DesignWidth, scalePermille)) / 2,
            (viewport.Height - Scale(document.DesignHeight, scalePermille)) / 2,
            Scale(document.DesignWidth, scalePermille),
            Scale(document.DesignHeight, scalePermille));

        var byId = new Dictionary<HudElementId, HudElement>(elements.Length);
        foreach (var element in elements)
        {
            if (element is not null)
            {
                byId[element.Id] = element;
            }
        }

        var depths = new Dictionary<HudElementId, int>(elements.Length);
        var bounds = new Dictionary<HudElementId, HudBounds>(elements.Length);

        // Resolve parents before children. The walk is bounded by the element count so a document that
        // slipped past the validator still terminates instead of hanging the client.
        var pending = new List<HudElement>(elements.Length);
        foreach (var element in elements)
        {
            if (element is not null && !element.Id.IsEmpty)
            {
                pending.Add(element);
            }
        }

        var resolved = new List<HudLayoutElement>(pending.Count);
        var guard = 0;
        while (pending.Count > 0 && guard++ <= byId.Count)
        {
            var next = new List<HudElement>(pending.Count);
            foreach (var element in pending)
            {
                if (DependsOnUnresolvedParent(element, byId, bounds))
                {
                    next.Add(element);
                    continue;
                }

                HudBounds parentBounds = element.Parent.IsEmpty || !bounds.TryGetValue(element.Parent, out var parent)
                    ? content
                    : parent;

                HudBounds elementBounds = Resolve(element, parentBounds, scalePermille);
                bounds[element.Id] = elementBounds;
                depths[element.Id] = Depth(element, byId);
                resolved.Add(new HudLayoutElement(element, elementBounds, depths[element.Id]));
            }

            if (next.Count == pending.Count)
            {
                // A cycle the validator would have rejected. Emit nothing for the unresolved elements.
                break;
            }

            pending = next;
        }

        resolved.Sort(static (left, right) =>
        {
            var result = left.Element.ZOrder.CompareTo(right.Element.ZOrder);
            return result != 0 ? result : left.Element.Id.CompareTo(right.Element.Id);
        });

        return new HudLayout(viewport, content, [.. resolved]);
    }

    /// <summary>Scales one design-unit value to viewport pixels.</summary>
    /// <param name="designUnits">The value in design units.</param>
    /// <param name="scalePermille">The uniform scale in per mille.</param>
    /// <returns>The scaled value, rounded toward zero.</returns>
    public static int Scale(int designUnits, int scalePermille) =>
        (int)((long)designUnits * scalePermille / 1000);

    private static HudBounds Resolve(HudElement element, HudBounds parent, int scalePermille)
    {
        int left = Scale(element.Offset.Left, scalePermille);
        int top = Scale(element.Offset.Top, scalePermille);
        int right = Scale(element.Offset.Right, scalePermille);
        int bottom = Scale(element.Offset.Bottom, scalePermille);

        int width = element.Size.StretchWidth
            ? Math.Max(0, parent.Width - left - right)
            : Scale(element.Size.Width, scalePermille);

        int height = element.Size.StretchHeight
            ? Math.Max(0, parent.Height - top - bottom)
            : Scale(element.Size.Height, scalePermille);

        // A stretched axis is fully described by its two insets: the anchor is irrelevant, because the
        // element already fills the span the insets leave. A fixed axis hangs from the anchor point and is
        // then shifted by the leading inset.
        int x = element.Size.StretchWidth
            ? parent.X + left
            : parent.X + ((parent.Width - width) * HudAnchors.HorizontalPermille(element.Anchor) / 1000) + left;

        int y = element.Size.StretchHeight
            ? parent.Y + top
            : parent.Y + ((parent.Height - height) * HudAnchors.VerticalPermille(element.Anchor) / 1000) + top;

        return new HudBounds(x, y, Math.Max(0, width), Math.Max(0, height));
    }

    private static bool DependsOnUnresolvedParent(
        HudElement element,
        Dictionary<HudElementId, HudElement> byId,
        Dictionary<HudElementId, HudBounds> bounds)
    {
        if (element.Parent.IsEmpty)
        {
            return false;
        }

        if (!byId.ContainsKey(element.Parent))
        {
            // Unknown parent: validate first. Layout still anchors it to the content surface so a bad
            // document renders instead of crashing the window.
            return false;
        }

        return !bounds.ContainsKey(element.Parent);
    }

    private static int Depth(HudElement element, Dictionary<HudElementId, HudElement> byId)
    {
        var depth = 0;
        HudElementId current = element.Parent;
        while (!current.IsEmpty && byId.TryGetValue(current, out HudElement? parent) && depth <= byId.Count)
        {
            depth++;
            current = parent.Parent;
        }

        return depth;
    }
}
