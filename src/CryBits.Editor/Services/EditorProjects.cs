using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Folders;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Editor.Services;

/// <summary>Opens a game folder with the effects and definition types of the game's modules.</summary>
public static class EditorProjects
{
    /// <summary>Opens a game folder.</summary>
    /// <param name="path">The folder.</param>
    /// <param name="effects">The effects content may name; those of the game's modules when omitted.</param>
    /// <exception cref="ProjectFolderException">The folder or one of its modules cannot be read.</exception>
    public static ProjectFolder Open(string path, ContentVocabulary? effects = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = Path.GetFullPath(path);
        ContentVocabulary registry;
        IReadOnlyList<Type> definitionTypes;
        try
        {
            registry = effects ?? ModuleFolder.LoadEffects(root, new RpgShared());
            definitionTypes = ModuleFolder.LoadDefinitionTypes(root, new RpgShared());
        }
        catch (ModuleException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }

        return ProjectFolder.Open(path, registry, definitionTypes);
    }
}
