using CryBits.Content.Cli.Commands;
using CryBits.Content.Cli.Infrastructure;
using CryBits.Content.Cli.Services;
using Spectre.Console;
using Spectre.Console.Cli;

var console = AnsiConsole.Console;
var builds = new ContentBuildService();

var registrar = new TypeRegistrar();
registrar.RegisterInstance(typeof(IAnsiConsole), console);
registrar.RegisterInstance(typeof(ContentBuildService), builds);
registrar.RegisterInstance(typeof(ValidateCommand), new ValidateCommand(builds, console));
registrar.RegisterInstance(typeof(BuildCommand), new BuildCommand(builds, console));

var app = new CommandApp(registrar);
app.Configure(config =>
{
    config.SetApplicationName("crybits");
    config.UseStrictParsing();

    config.AddCommand<ValidateCommand>("validate")
        .WithDescription("Validate an authoring workspace ");
    config.AddCommand<BuildCommand>("build")
        .WithDescription("Compile a deterministic content bundle ");
    config.AddCommand<CryBits.Mcp.McpCommand>("mcp")
        .WithDescription("Serve the play tools to an AI agent over stdio ");
});

return await app.RunAsync(args);
