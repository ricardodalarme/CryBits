using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Reading;
using CryBits.Content.Rules;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>
/// <c>rules.json</c>: the game rules as <see cref="RulesJson"/> writes them, plus the fallback locale.
/// </summary>
internal static class RulesDocument
{
    private const string FallbackLocale = "fallbackLocale";

    /// <summary>The rules and localization fallback of one document.</summary>
    /// <param name="Rules">The rules; the defaults when the document is wrong.</param>
    /// <param name="FallbackLocale">The fallback locale code.</param>
    internal readonly record struct Content(GameRules Rules, string FallbackLocale);

    /// <summary>What a document that cannot be read stands for.</summary>
    internal static Content Default => new(GameRules.Default, "en");

    internal static JsonObject Write(GameRules rules, string fallbackLocale)
    {
        var json = RulesJson.Write(rules);
        json[FallbackLocale] = fallbackLocale;
        return json;
    }

    internal static Content Read(byte[] bytes, string relativePath, CompileDiagnosticBag diagnostics)
    {
        var source = CompileSources.Document(relativePath);
        if (!AuthoringJson.HasValidSyntax(bytes, source, diagnostics))
        {
            return Default;
        }

        if (JsonNode.Parse(bytes) is not JsonObject document)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                "The rules document is not a JSON object.",
                source,
                "Replace the document with a JSON object."
            );
            return Default;
        }

        return Read(document, relativePath, diagnostics);
    }

    internal static Content Read(JsonObject document, string relativePath, CompileDiagnosticBag diagnostics)
    {
        var source = CompileSources.Document(relativePath);
        var rules = (JsonObject)document.DeepClone();
        var fallback = "en";
        try
        {
            if (rules.TryGetPropertyValue(FallbackLocale, out var node))
            {
                rules.Remove(FallbackLocale);
                fallback =
                    node?.GetValue<string>() is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : "en";
            }

            return new Content(RulesJson.Read(rules), fallback);
        }
        catch (ArgumentException exception)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidValue,
                FormattableString.Invariant($"A rule is out of range: {exception.Message}"),
                source,
                "Correct the value named in the message and recompile."
            );
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            diagnostics.Error(
                CompileDiagnosticCodes.InvalidDocument,
                FormattableString.Invariant($"The rules document is not valid: {exception.Message}"),
                source,
                "Add every rule group with its values, and remove unknown fields."
            );
        }

        return new Content(GameRules.Default, fallback);
    }
}
