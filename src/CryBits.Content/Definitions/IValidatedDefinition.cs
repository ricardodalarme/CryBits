namespace CryBits.Content.Definitions;

/// <summary>A definition with rules of its own, checked when content is loaded.</summary>
public interface IValidatedDefinition
{
    /// <summary>One sentence per problem, naming the field and how to fix it. Empty when all is well.</summary>
    IEnumerable<string> Validate();
}
