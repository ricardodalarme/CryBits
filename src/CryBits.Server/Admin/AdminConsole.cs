using System.Text;

namespace CryBits.Server.Admin;

/// <summary>Parses one line typed at the server console into an administrative command.</summary>
/// <remarks>
/// The grammar is intentionally simple: whitespace separates the command name and positional arguments,
/// and double quotes group an argument that contains spaces. Unbalanced quotes become an invalid-arguments
/// command, never an exception escaping the console loop.
/// </remarks>
public static class AdminConsoleParser
{
    /// <summary>Parses one console line.</summary>
    /// <param name="line">The typed line.</param>
    /// <returns>
    /// The command, or a command whose arguments are absent when the line is blank or malformed; the
    /// caller checks <see cref="TryParse"/> instead of guessing whether a command ran.
    /// </returns>
    public static AdminCommand Parse(string? line)
    {
        _ = TryParse(line, out var command, out var error);
        return error is null
            ? command
            : new AdminCommand(string.Empty, [], HostAdminAuthorization.HostRequester) { ArgumentError = error };
    }

    /// <summary>Parses one console line.</summary>
    /// <param name="line">The typed line.</param>
    /// <param name="command">The parsed command when successful.</param>
    /// <param name="error">A human-readable parse error, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the line named a command.</returns>
    public static bool TryParse(string? line, out AdminCommand command, out string? error)
    {
        command = new AdminCommand(string.Empty, [], HostAdminAuthorization.HostRequester);
        error = null;

        if (string.IsNullOrWhiteSpace(line))
        {
            error = "A command name is required.";
            return false;
        }

        var tokens = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var hasToken = false;

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (character == '"')
            {
                quoted = !quoted;
                hasToken = true;
                continue;
            }

            if (!quoted && char.IsWhiteSpace(character))
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }

                continue;
            }

            current.Append(character);
            hasToken = true;
        }

        if (quoted)
        {
            error = "A quoted argument is not closed.";
            return false;
        }

        if (hasToken)
        {
            tokens.Add(current.ToString());
        }

        if (tokens.Count == 0)
        {
            error = "A command name is required.";
            return false;
        }

        command = new AdminCommand(
            tokens[0],
            tokens.GetRange(1, tokens.Count - 1),
            HostAdminAuthorization.HostRequester
        );
        return true;
    }
}
