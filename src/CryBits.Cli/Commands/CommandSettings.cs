using CryBits.Content;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Options shared by local commands.</summary>
public class LocalCommandSettings : CommandSettings
{
    /// <summary>Whether to emit stable JSON instead of human text.</summary>
    [CommandOption("--json")]
    public bool Json { get; set; }
}

/// <summary>Options of <c>validate</c>.</summary>
public class ValidateSettings : LocalCommandSettings
{
    /// <summary>The authoring root.</summary>
    [CommandArgument(0, "<path>")]
    public string Path { get; set; } = string.Empty;

    /// <summary>The asset root, or the sibling <c>assets</c> directory.</summary>
    [CommandOption("--assets <PATH>")]
    public string? Assets { get; set; }

    /// <summary>The revision to validate under, or empty to allocate one.</summary>
    [CommandOption("--revision <REVISION>")]
    public string? Revision { get; set; }
}

/// <summary>Options of <c>build</c>.</summary>
public sealed class BuildSettings : ValidateSettings
{
    /// <summary>The bundle output path.</summary>
    [CommandOption("--output <PATH>")]
    public string Output { get; set; } = "content.cbz";

    /// <summary>A folder of module DLLs, and optionally module definitions, to copy into the game folder.</summary>
    [CommandOption("--modules <PATH>")]
    public string? Modules { get; set; }
}
