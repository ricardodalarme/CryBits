using System.Globalization;
using CryBits.Client.Input;
using CryBits.Client.Modules;
using CryBits.Content.Localization;
using CryBits.Contracts.Events;
using Mining.Shared;

namespace Mining.Client;

public sealed class MiningClient : IClientModule
{
    public void Configure(ClientBuilder client) => client
        .AddValue("mining.level", (MiningSkill skill) => skill.Level)
        .BindCommand(
            "mygame.mine",
            InputControl.E,
            input => new Mine(input.Target),
            when: input => input.TargetKind == EntityKind.Npc && input.TargetNpc == MiningContent.NodeDefinition)
        .HandleEvent<Mined>((mined, events) => events.Log(string.Format(
            CultureInfo.InvariantCulture,
            events.Text(new LocalizationKey("mining.mined")),
            events.NameOf(mined.Ore),
            mined.ExperienceGained,
            mined.Level)));
}
