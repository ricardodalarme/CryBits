using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CryBits.Editor.Ui.Reveal;

/// <summary>One step of a validation path, such as <c>pages[0]</c>.</summary>
/// <param name="Name">The property name.</param>
/// <param name="Index">The row in that list, when the step names one.</param>
public readonly record struct ValidationStep(string Name, int? Index);

/// <summary>The field a validation message names, such as <c>pages[0].commands[2].conditions[0]</c>.</summary>
/// <param name="Steps">The steps from the document to the field.</param>
public sealed partial record ValidationPath(ImmutableArray<ValidationStep> Steps)
{
    /// <param name="message">The validation message.</param>
    /// <summary>The path quoted in a message, or <see langword="null"/> when it names no field.</summary>
    public static ValidationPath? In(string message)
    {
        foreach (Match match in Quoted().Matches(message))
        {
            var path = match.Groups["path"].Value;
            // A lone quoted word is a field only when the message says so; otherwise it is somebody's name.
            if (path.AsSpan().IndexOfAny('.', '[') < 0 && !match.Groups["said"].Success)
            {
                continue;
            }

            return new ValidationPath([.. path.Split('.').Select(Parse)]);
        }

        return null;
    }

    private static ValidationStep Parse(string part)
    {
        var bracket = part.IndexOf('[', StringComparison.Ordinal);
        return bracket < 0
            ? new ValidationStep(part, null)
            : new ValidationStep(
                part[..bracket],
                int.Parse(part.AsSpan()[(bracket + 1)..^1], CultureInfo.InvariantCulture)
            );
    }

    [GeneratedRegex(@"(?<said>\b(field|at) )?'(?<path>[a-z]\w*(\[\d+\])?(\.[a-z]\w*(\[\d+\])?)*)'")]
    private static partial Regex Quoted();
}
