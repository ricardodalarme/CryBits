using CryBits.Input;
using CryBits.Modules.Client;
using Mining.Shared;

namespace Mining.Client;

public sealed class MiningClient : IClientModule
{
    public void Configure(ClientBuilder client) => client
        .AddValue("mining.level", (MiningSkill skill) => skill.Level)
        .BindCommand("mygame.mine", InputControl.E, input => new Mine(input.Target));
}
