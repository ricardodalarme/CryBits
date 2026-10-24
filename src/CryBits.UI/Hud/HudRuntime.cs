using CryBits.Core.Ids;
using System.Diagnostics.CodeAnalysis;
using System.Collections.Immutable;

namespace CryBits.UI.Hud;

/// <summary>
/// Resolves a document's elements by stable id and lays them out for a viewport.
/// </summary>
/// <remarks>
/// <para>
/// The runtime is built once per document revision. It validates the document's structural invariants at
/// construction and throws <see cref="HudValidationException"/> when they do not hold, because a document
/// that cannot be resolved must never reach a player as a half-rendered HUD.
/// </para>
/// <para>
/// <b>Missing element rule.</b> <see cref="GetElement"/> throws
/// <see cref="HudElementMissingException"/> rather than returning <see langword="null"/>: a binding that
/// names an element the document does not define is a startup error, not a runtime absence. A screen that
/// needs an element declares it in its required-element list and fails to construct instead of rendering a
/// plausible but wrong HUD.
/// </para>
/// </remarks>
public sealed class HudRuntime
{
    private readonly ImmutableArray<HudElement> _elements;
    private readonly Dictionary<HudElementId, HudElement> _byId;

    /// <summary>Creates a runtime over one structurally valid document.</summary>
    /// <param name="document">The document to resolve.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="HudValidationException">The document is structurally invalid.</exception>
    public HudRuntime(HudDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        HudValidationReport report = HudValidator.ValidateStructure(document);
        if (report.HasErrors)
        {
            throw new HudValidationException(document.Id, report);
        }

        Document = document;
        _elements = document.SafeElements;
        _byId = new Dictionary<HudElementId, HudElement>(_elements.Length);
        foreach (var element in _elements)
        {
            _byId[element.Id] = element;
        }
    }

    /// <summary>The document the runtime resolves.</summary>
    public HudDocument Document { get; }

    /// <summary>The elements in authoring order.</summary>
    public ImmutableArray<HudElement> Elements => _elements;

    /// <summary>Gets one element by id.</summary>
    /// <param name="id">The element id.</param>
    /// <returns>The authored element.</returns>
    /// <exception cref="HudElementMissingException">The document does not define the id.</exception>
    public HudElement GetElement(HudElementId id) =>
        _byId.TryGetValue(id, out HudElement? element)
            ? element
            : throw new HudElementMissingException(id, Document.Id);

    /// <summary>Attempts to get one element by id.</summary>
    /// <param name="id">The element id.</param>
    /// <param name="element">The authored element, when present.</param>
    /// <returns><see langword="true"/> when the document defines the id.</returns>
    public bool TryGetElement(HudElementId id, [NotNullWhen(true)] out HudElement? element) => _byId.TryGetValue(id, out element);

    /// <summary>Lays the document out for a viewport.</summary>
    /// <param name="viewport">The viewport size.</param>
    /// <returns>The resolved layout.</returns>
    public HudLayout Layout(HudViewport viewport) => HudLayoutEngine.Layout(Document, viewport);
}
