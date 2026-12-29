using CryBits.Content.Definitions;

namespace CryBits.Content.Validation;

/// <summary>Validation rules for variable definitions.</summary>
internal static class VariableValidationRules
{
    internal static void ValidateVariables(ValidationContext context)
    {
        var seen = new HashSet<(VariableScope, string)>();
        foreach (var variable in context.Definitions.Variables.All)
        {
            var source = ValidationSources.Definition("variable", variable.Id.Value);
            if (!seen.Add((variable.Scope, variable.Key)))
            {
                context.Error(
                    ValidationCodes.DuplicateId,
                    FormattableString.Invariant(
                        $"Another {variable.Scope} variable already uses the key '{variable.Key}'. Choose a unique key."
                    ),
                    source
                );
            }

            if (
                variable.MinValue.HasValue
                && variable.MaxValue.HasValue
                && variable.MinValue.Value > variable.MaxValue.Value
            )
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"Variable '{variable.Key}' has minValue ({variable.MinValue.Value}) greater than maxValue ({variable.MaxValue.Value})."
                    ),
                    source
                );
            }

            if (variable.DefaultText.Length > VariableDefinition.MaxTextLength)
            {
                context.Error(
                    ValidationCodes.InvalidLimit,
                    FormattableString.Invariant(
                        $"Variable '{variable.Key}' default text exceeds {VariableDefinition.MaxTextLength} characters."
                    ),
                    source
                );
            }
        }
    }
}
