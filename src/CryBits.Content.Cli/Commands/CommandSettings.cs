using Spectre.Console.Cli;

namespace CryBits.Content.Cli.Commands;

/// <summary>Options shared by local commands.</summary>
public class LocalCommandSettings : CommandSettings
{
    /// <summary>Whether to emit stable JSON instead of human text.</summary>
    [CommandOption("--json")]
    public bool Json { get; set; }
}

/// <summary>Options shared by commands that contact the content service.</summary>
public class RemoteCommandSettings : LocalCommandSettings
{
    /// <summary>The gRPC endpoint. Defaults to <c>CRYBITS_CONTENT_SERVER</c>.</summary>
    [CommandOption("--server <URL>")]
    public string? Server { get; set; }

    /// <summary>The bearer token. Defaults to <c>CRYBITS_CONTENT_TOKEN</c>.</summary>
    [CommandOption("--token <TOKEN>")]
    public string? Token { get; set; }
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
}

/// <summary>Options of <c>publish</c>.</summary>
public sealed class PublishSettings : RemoteCommandSettings
{
    /// <summary>The authoring root.</summary>
    [CommandArgument(0, "<path>")]
    public string Path { get; set; } = string.Empty;

    /// <summary>The asset root, or the sibling <c>assets</c> directory.</summary>
    [CommandOption("--assets <PATH>")]
    public string? Assets { get; set; }

    /// <summary>The revision to publish, or empty to allocate one.</summary>
    [CommandOption("--revision <REVISION>")]
    public string? Revision { get; set; }
}

/// <summary>Options of <c>promote</c> and <c>rollback</c>.</summary>
public sealed class RevisionActionSettings : RemoteCommandSettings
{
    /// <summary>The revision to make live.</summary>
    [CommandArgument(0, "<revision>")]
    public string Revision { get; set; } = string.Empty;
}

/// <summary>Options of <c>list</c>.</summary>
public sealed class ListSettings : RemoteCommandSettings
{
    /// <summary>The page offset.</summary>
    [CommandOption("--offset <COUNT>")]
    public int Offset { get; set; }

    /// <summary>The page size.</summary>
    [CommandOption("--limit <COUNT>")]
    public int Limit { get; set; } = 50;
}

/// <summary>Options of <c>watch</c>.</summary>
public sealed class WatchSettings : RemoteCommandSettings
{
    /// <summary>Resume after this revision.</summary>
    [CommandOption("--after <REVISION>")]
    public string? After { get; set; }
}
