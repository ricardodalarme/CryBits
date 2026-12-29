namespace CryBits.Content.Definitions;

/// <summary>The content a game's modules add: their effect kinds and their definition types.</summary>
/// <param name="Effects">The effect, condition and event command vocabulary the modules register.</param>
/// <param name="DefinitionTypes">The definition record types the modules register, in number order.</param>
public sealed record ContentModules(ContentVocabulary Effects, IReadOnlyList<Type> DefinitionTypes)
{
    /// <summary>The content of a game without modules.</summary>
    public static ContentModules BuiltIn { get; } = new(ContentVocabulary.BuiltIn, []);
}
