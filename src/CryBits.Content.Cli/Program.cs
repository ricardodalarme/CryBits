using CryBits.Content.Cli.Commands;
using CryBits.Content.Cli.Infrastructure;
using CryBits.Content.Cli.Services;
using Spectre.Console;
using Spectre.Console.Cli;

var console = AnsiConsole.Console;
var builds = new ContentBuildService();
var clients = new ContentClientFactory();

var registrar = new TypeRegistrar();
registrar.RegisterInstance(typeof(IAnsiConsole), console);
registrar.RegisterInstance(typeof(ContentBuildService), builds);
registrar.RegisterInstance(typeof(IContentClientFactory), clients);
registrar.RegisterInstance(typeof(ValidateCommand), new ValidateCommand(builds, console));
registrar.RegisterInstance(typeof(BuildCommand), new BuildCommand(builds, console));
registrar.RegisterInstance(typeof(PublishCommand), new PublishCommand(builds, clients, console));
registrar.RegisterInstance(typeof(PromoteCommand), new PromoteCommand(clients, console));
registrar.RegisterInstance(typeof(RollbackCommand), new RollbackCommand(clients, console));
registrar.RegisterInstance(typeof(ListCommand), new ListCommand(clients, console));
registrar.RegisterInstance(typeof(WatchCommand), new WatchCommand(clients, console));

var app = new CommandApp(registrar);
app.Configure(config =>
{
    config.SetApplicationName("content");
    config.UseStrictParsing();

    config.AddCommand<ValidateCommand>("validate")
        .WithDescription("Validate an authoring workspace without contacting a server.");
    config.AddCommand<BuildCommand>("build")
        .WithDescription("Compile a deterministic content bundle without contacting a server.");
    config.AddCommand<PublishCommand>("publish")
        .WithDescription("Compile and publish a content revision to the content service.");
    config.AddCommand<PromoteCommand>("promote")
        .WithDescription("Promote a validated revision to live.");
    config.AddCommand<RollbackCommand>("rollback")
        .WithDescription("Roll back to a previous revision.");
    config.AddCommand<ListCommand>("list")
        .WithDescription("List revisions newest first.");
    config.AddCommand<WatchCommand>("watch")
        .WithDescription("Stream revision lifecycle changes.");
});

return await app.RunAsync(args);
