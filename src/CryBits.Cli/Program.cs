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
registrar.RegisterInstance(typeof(HistoryFollowCommand), new HistoryFollowCommand(console));
registrar.RegisterInstance(typeof(HistoryDayCommand), new HistoryDayCommand(console));
registrar.RegisterInstance(typeof(HistoryReportCommand), new HistoryReportCommand(console));
registrar.RegisterInstance(typeof(HistoryGiveCommand), new HistoryGiveCommand(console));
registrar.RegisterInstance(typeof(HistoryTakeCommand), new HistoryTakeCommand(console));
registrar.RegisterInstance(typeof(HistoryUndoTradeCommand), new HistoryUndoTradeCommand(console));
registrar.RegisterInstance(typeof(HistoryPruneCommand), new HistoryPruneCommand(console));
registrar.RegisterInstance(typeof(AgentRunCommand), new AgentRunCommand(console));

var app = new CommandApp(registrar);
app.Configure(config =>
{
    config.SetApplicationName("crybits");
    config.UseStrictParsing();

    config.AddCommand<ValidateCommand>("validate").WithDescription("Validate an authoring workspace ");
    config.AddCommand<BuildCommand>("build").WithDescription("Compile a deterministic content bundle ");
    config
        .AddCommand<BackupCommand>("backup")
        .WithDescription("Back up the database and game folder, verify the backup, and keep the newest ones ");
    config
        .AddCommand<RestoreCommand>("restore")
        .WithDescription("Restore a whole backup or one character, showing what is lost first ");
    config.AddBranch("history", history =>
    {
        history.SetDescription("Find, trace and repair item and money changes ");
        history
            .AddCommand<HistoryFollowCommand>("follow")
            .WithDescription("Follow one trace, ledger entry or item through the history ");
        history
            .AddCommand<HistoryDayCommand>("day")
            .WithDescription("Show one character's day from the item and money history ");
        history
            .AddCommand<HistoryReportCommand>("report")
            .WithDescription("Money by reason, richest characters and alerts ");
        history
            .AddCommand<HistoryGiveCommand>("give")
            .WithDescription("Give items or money to a character as a recorded repair ");
        history
            .AddCommand<HistoryTakeCommand>("take")
            .WithDescription("Take items or money from a character as a recorded repair ");
        history
            .AddCommand<HistoryUndoTradeCommand>("undo-trade")
            .WithDescription("Preview or apply the reversal of one trade from the ledger ");
        history
            .AddCommand<HistoryPruneCommand>("prune")
            .WithDescription("Remove history rows older than a date, optionally one kind ");
    });
    config
        .AddCommand<CryBits.Cli.Mcp.McpCommand>("mcp")
        .WithDescription("Serve the play tools to an AI agent over stdio ");
    config
        .AddCommand<AgentRunCommand>("agent-run")
        .WithDescription(
            "Run exploratory agent test missions with time and cost limits and produce a deduplicated report "
        );
});

return await app.RunAsync(args);
