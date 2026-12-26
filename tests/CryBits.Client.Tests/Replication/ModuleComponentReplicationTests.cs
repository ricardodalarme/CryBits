using CryBits.Client.Replication;
using CryBits.Contracts.Modules;
using Mining.Shared;

namespace CryBits.Client.Tests.Replication;

public sealed class ModuleComponentReplicationTests
{
    [Fact]
    public void A_seen_module_component_reaches_the_client_as_its_struct()
    {
        var model = new GameBuilder().Add<MiningShared>().Build();
        var number = model.Components.NumberOf<MiningSkill>();
        var skill = new MiningSkill(3, 25, 0);
        var bytes = ComponentBytes.Of(in skill);
        byte[] set = [(byte)number, 0, (byte)bytes.Length, 0, .. bytes];

        var read = new ReplicaComponentReader(model).Read(set);

        Assert.Single(read.Components);
        Assert.Equal(skill, read.Find<MiningSkill>());
    }
}
