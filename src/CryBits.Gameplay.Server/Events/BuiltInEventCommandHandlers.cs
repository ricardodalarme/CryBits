using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Events;

/// <summary>The engine's event commands, each on the same handler route a game's command uses.</summary>
internal static class BuiltInEventCommands
{
    private static readonly Lazy<EventCommandHandlers> Built = new(Create);

    internal static EventCommandHandlers Handlers => Built.Value;

    internal static void Configure(ServerBuilder server)
    {
        server
            .AddEventCommandHandler(new EndCommandHandler())
            .AddEventCommandHandler(new IfCommandHandler())
            .AddEventCommandHandler(new SayCommandHandler())
            .AddEventCommandHandler(new ChoicesCommandHandler())
            .AddEventCommandHandler(new WaitCommandHandler())
            .AddEventCommandHandler(new VisualCommandHandler())
            .AddEventCommandHandler(new NoticeCommandHandler())
            .AddEventCommandHandler(new SoundCommandHandler())
            .AddEventCommandHandler(new MusicCommandHandler())
            .AddEventCommandHandler(new LookCommandHandler())
            .AddEventCommandHandler(new TitleCommandHandler())
            .AddEventCommandHandler(new NameColorCommandHandler())
            .AddEventCommandHandler(new QuestCommandHandler())
            .AddEventCommandHandler(new HideNpcCommandHandler())
            .AddEventCommandHandler(new SpawnNpcCommandHandler())
            .AddEventCommandHandler(new RemoveNpcCommandHandler())
            .AddEventCommandHandler(new CutsceneCommandHandler())
            .AddEventCommandHandler(new ShopCommandHandler())
            .AddEventCommandHandler(new CraftingCommandHandler())
            .AddEventCommandHandler(new BankCommandHandler())
            .AddEventCommandHandler(new FaceCommandHandler())
            .AddEventCommandHandler(new WalkCommandHandler())
            .AddEventCommandHandler(new EffectsCommandHandler());
    }

    private static EventCommandHandlers Create()
    {
        var game = new GameBuilder();
        Configure(game.Part<ServerBuilder>());
        var model = game.Build();
        return model.Part<ServerModel>().EventCommandHandlers;
    }
}

internal static class EventRefusals
{
    internal static void Reject(in EventCommandContext context, uint sequence, CommandRejectionReason reason) =>
        context.Events?.Emit(new CommandRejectedEvent(context.Actor, sequence, reason, context.Tick.Tick));
}
