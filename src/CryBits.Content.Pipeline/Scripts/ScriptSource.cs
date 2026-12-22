namespace CryBits.Content.Pipeline.Scripts;

/// <summary>
/// One C# script source file to compile.
/// </summary>
/// <remarks>
/// The path is the script's identity inside the game folder, such as <c>MagicChest.cs</c> or
/// <c>shop/Discount.cs</c>. It is what diagnostics name and what Roslyn records when it compiles
/// the file, so callers should pass a relative path with forward slashes. The compiler normalizes
/// backslashes to forward slashes, but does not resolve the path against the file system.
/// </remarks>
/// <param name="Path">The relative script path shown in diagnostics and compilation.</param>
/// <param name="Text">The C# source text.</param>
public sealed record ScriptSource(string Path, string Text);
