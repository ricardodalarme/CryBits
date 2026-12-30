using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Death;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>The engine's effect handlers, added through the same public route a game's effect uses.</summary>
internal static class BuiltInEffectHandlers
{
    private static readonly Lazy<EffectHandlerRegistry> Built = new(Create);

    internal static EffectHandlerRegistry Handlers => Built.Value;

    internal static void Configure(ServerBuilder server)
    {
        server
            .AddEffectHandler(new LearnSpellEffectHandler())
            .AddEffectHandler(new LearnRecipeEffectHandler())
            .AddEffectHandler(new DashEffectHandler())
            .AddEffectHandler(new DamageEffectHandler())
            .AddEffectHandler(new HealEffectHandler())
            .AddEffectHandler(new ChangeVitalEffectHandler())
            .AddEffectHandler(new GiveItemEffectHandler())
            .AddEffectHandler(new TakeItemEffectHandler())
            .AddEffectHandler(new GiveExperienceEffectHandler())
            .AddEffectHandler(new WarpEffectHandler())
            .AddEffectHandler(new SetRespawnEffectHandler(), writes: [typeof(RespawnLocation)])
            .AddEffectHandler(new ApplyStatusEffectHandler())
            .AddEffectHandler(new RemoveStatusEffectHandler())
            .AddEffectHandler(new SetVariableEffectHandler())
            .AddEffectHandler(new FullRestoreEffectHandler())
            .AddEffectHandler(new DrainEffectHandler())
            .AddEffectHandler(new ReviveEffectHandler())
            .AddEffectHandler(new GiveStatPointsEffectHandler())
            .AddEffectHandler(new ChangeClassEffectHandler())
            .AddEffectHandler(new PlayVisualEffectHandler())
            .AddEffectHandler(new ResetStatsEffectHandler())
            .AddEffectHandler(new SummonEffectHandler());
    }

    private static EffectHandlerRegistry Create()
    {
        var game = new GameBuilder();
        game.Add<DeathModule>();
        Configure(game.Part<ServerBuilder>());
        return game.Build().Part<ServerModel>().EffectHandlers;
    }
}
