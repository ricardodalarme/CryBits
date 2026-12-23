using System.Collections.Immutable;

namespace CryBits.Content.Catalogs;

/// <summary>One module definition as a game bundle carries it, before its module reads it.</summary>
/// <param name="Type">The registered definition name, such as <c>mygame.ore</c>.</param>
/// <param name="File">The source file, such as <c>definitions/mygame.ore/copper.json</c>, to name in errors.</param>
/// <param name="Json">The definition as UTF-8 JSON.</param>
public sealed record ModuleDefinitionDocument(string Type, string File, ImmutableArray<byte> Json);
