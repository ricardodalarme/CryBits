using CryBits.Cli.Commands;
using CryBits.Cli.Infrastructure;
using CryBits.Cli.Services;
using Spectre.Console;
using Spectre.Console.Cli;

var console = AnsiConsole.Console;
var builds = new ContentBuildService();

var registrar = new TypeRegistrar();
registrar.RegisterInstance(typeof(IAnsiConsole), console);
registrar.RegisterInstance(typeof(ContentBuildService), builds);
registrar.RegisterInstance(typeof(ValidateCommand), new ValidateCommand(builds, console));
registrar.RegisterInstance(typeof(BuildCommand), new BuildCommand(builds, console));
registrar.RegisterInstance(typeof(BackupCommand), new BackupCommand(console));
registrar.RegisterInstance(typeof(RestoreCommand), new RestoreCommand(console));

var app = new CommandApp(registrar);
app.Configure(config =>
{
    config.SetApplicationName("crybits");
    config.UseStrictParsing();

    config.AddCommand<ValidateCommand>("validate")
        .WithDescription("Validate an authoring workspace ");
    config.AddCommand<BuildCommand>("build")
        .WithDescription("Compile a deterministic content bundle ");
    config.AddCommand<BackupCommand>("backup")
        .WithDescription("Back up the database and game folder, verify the backup, and keep the newest ones ");
    config.AddCommand<RestoreCommand>("restore")
        .WithDescription("Restore a whole backup or one character, showing what is lost first ");
    config.AddCommand<CryBits.Cli.Mcp.McpCommand>("mcp")
        .WithDescription("Serve the play tools to an AI agent over stdio ");
});

return await app.RunAsync(args);
