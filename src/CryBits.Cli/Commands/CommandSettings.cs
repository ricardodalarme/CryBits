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

/// <summary>Options of <c>app</c>.</summary>
public sealed class AppSettingsOptions : LocalCommandSettings
{
    /// <summary>The game folder.</summary>
    [CommandArgument(0, "<path>")]
    public string Path { get; set; } = string.Empty;

    /// <summary><c>android</c> or <c>ios</c>; the game must list it.</summary>
    [CommandOption("--platform <NAME>")]
    public string Platform { get; set; } = string.Empty;

    /// <summary>
    /// A folder <c>build</c> already wrote, to package the very content the server runs; without it the game is
    /// built anew, with a new revision.
    /// </summary>
    [CommandOption("--content <PATH>")]
    public string? Content { get; set; }

    /// <summary>The folder that receives the app.</summary>
    [CommandOption("--output <PATH>")]
    public string Output { get; set; } = "apps";

    /// <summary>Whether to build for players instead of for trying.</summary>
    [CommandOption("--release")]
    public bool Release { get; set; }

    /// <summary>For iOS, whether to build for an iPhone, which needs signing, instead of the simulator.</summary>
    [CommandOption("--device")]
    public bool Device { get; set; }
}

/// <summary>Options of <c>backup</c>.</summary>
public sealed class BackupSettings : LocalCommandSettings
{
    /// <summary>The compiled game folder to include, or empty for the database only.</summary>
    [CommandOption("--game <PATH>")]
    public string? Game { get; set; }

    /// <summary>The database connection string.</summary>
    [CommandOption("--database <CONNECTION>")]
    public string Database { get; set; } = "Data Source=crybits.db";

    /// <summary>The database provider: <c>sqlite</c> or <c>postgres</c>, or empty to infer it.</summary>
    [CommandOption("--provider <PROVIDER>")]
    public string? Provider { get; set; }

    /// <summary>The folder that receives the backup.</summary>
    [CommandOption("--to <FOLDER>")]
    public string To { get; set; } = "backups";

    /// <summary>How many backups to keep in the output folder.</summary>
    [CommandOption("--keep <COUNT>")]
    public int Keep { get; set; } = Persistence.EntityFrameworkCore.Archive.BackupRequest.DefaultKeep;

    /// <summary>An optional second folder that receives an identical copy.</summary>
    [CommandOption("--copy-to <FOLDER>")]
    public string? CopyTo { get; set; }

    /// <summary>An optional password that encrypts the backup; <c>CRYBITS_BACKUP_PASSWORD</c> is used when absent.</summary>
    [CommandOption("--password <PASSWORD>")]
    public string? Password { get; set; }
}

/// <summary>Options of <c>restore</c>.</summary>
public sealed class RestoreSettings : LocalCommandSettings
{
    /// <summary>The backup file to restore.</summary>
    [CommandArgument(0, "<backup>")]
    public string Backup { get; set; } = string.Empty;

    /// <summary>The folder of a new test server to restore the database and game folder into.</summary>
    [CommandOption("--to <FOLDER>")]
    public string? To { get; set; }

    /// <summary>The target database connection string for an in-place or single-character restore.</summary>
    [CommandOption("--database <CONNECTION>")]
    public string? Database { get; set; }

    /// <summary>The database provider: <c>sqlite</c> or <c>postgres</c>, or empty to infer it.</summary>
    [CommandOption("--provider <PROVIDER>")]
    public string? Provider { get; set; }

    /// <summary>The target game folder for an in-place restore, or empty to restore only the database.</summary>
    [CommandOption("--game <FOLDER>")]
    public string? Game { get; set; }

    /// <summary>Restore one character by name or identity instead of the whole database.</summary>
    [CommandOption("--character <CHARACTER>")]
    public string? Character { get; set; }

    /// <summary>The backup password; <c>CRYBITS_BACKUP_PASSWORD</c> is used when absent.</summary>
    [CommandOption("--password <PASSWORD>")]
    public string? Password { get; set; }

    /// <summary>Confirm an in-place restore or a single-character write; without it the differences are only shown.</summary>
    [CommandOption("--force")]
    public bool Force { get; set; }
}
