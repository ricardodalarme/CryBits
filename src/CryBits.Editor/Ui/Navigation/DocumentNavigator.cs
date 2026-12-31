using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Editor.Ui.Reveal;

namespace CryBits.Editor.Ui.Navigation;

/// <summary>The one way from a document to the module that edits it.</summary>
/// <param name="modules">The modules, in shell order.</param>
/// <param name="show">Brings a module to the front.</param>
public sealed class DocumentNavigator(IReadOnlyList<EditorModuleViewModel> modules, Action<EditorModuleViewModel> show)
{
    /// <summary>Opens the module of a document and selects it there.</summary>
    /// <param name="path">The document.</param>
    /// <returns>Whether any module edits the document.</returns>
    public bool Reveal(DocumentPath path)
    {
        if (ModuleFor(path) is not { } module)
        {
            return false;
        }

        show(module);
        module.Reveal(path);
        return true;
    }

    /// <summary>Opens a document, and whatever hides one of its fields.</summary>
    /// <param name="path">The document.</param>
    /// <param name="field">The field inside it, when known.</param>
    internal bool Reveal(DocumentPath path, ValidationPath? field)
    {
        if (!Reveal(path))
        {
            return false;
        }

        if (field is not null)
        {
            ModuleFor(path)!.RevealField(field);
        }

        return true;
    }

    /// <summary>A document as an author reads it, such as <c>Maps › Old Mine</c>.</summary>
    /// <param name="path">The document.</param>
    public string Describe(DocumentPath path)
    {
        if (ModuleFor(path) is not { } module)
        {
            return path.ToString();
        }

        // A module named after its only kind says it already, as "Maps" does for a map.
        var kind = path.Type?.Title ?? path.Kind.ToString();
        string?[] parts =
        [
            module.Title,
            module.Title.StartsWith(kind, StringComparison.OrdinalIgnoreCase) ? null : kind,
            module.NameOf(path),
        ];
        return string.Join(" › ", parts.Where(static part => !string.IsNullOrEmpty(part)));
    }

    private EditorModuleViewModel? ModuleFor(DocumentPath path) =>
        modules.FirstOrDefault(module => module.Handles(path));
}
