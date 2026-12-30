using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Definitions.Kinds;

/// <summary>What the editor of one definition kind may use.</summary>
internal sealed record DefinitionEditorContext
{
    /// <summary>The session edits are staged into.</summary>
    public required Func<IProjectSession> Session { get; init; }

    public required Func<ContentSnapshot?> Draft { get; init; }

    public required Func<IEditorDialogs?> Dialogs { get; init; }

    public required DefinitionFormRegistry Forms { get; init; }

    public required EditorAssetImageSource Images { get; init; }

    public Func<AssetId, string?>? AssetName { get; init; }

    public Func<AssetId, string?>? AssetThumbnail { get; init; }

    public required Func<string?> ProjectFolder { get; init; }

    /// <summary>Joins several writes into one undo step.</summary>
    public required Func<IDisposable?> UndoGroup { get; init; }

    /// <summary>Opens a document where it is edited.</summary>
    public required Action<DocumentPath> Navigate { get; init; }
}
