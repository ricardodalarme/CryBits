using CryBits.Client.Screens;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;
using Mining.Shared;

namespace CryBits.Client.Tests.Screens;

public sealed class RefusalRegistryTests
{
    [Fact]
    public void Mining_module_registers_its_own_refusal_text_with_a_derived_wire_code()
    {
        var model = new GameBuilder().Add<RpgShared>().Add<MiningShared>().Build();
        Assert.True(model.Refusals.TryGet("mining.too_hard", out var entry));
        Assert.NotNull(entry);
        Assert.True(entry.Code > (ushort)CommandRejectionReason.SummonLimit);
        Assert.Equal("mining.too_hard", entry.TextKey);
        Assert.Equal(
            "You are not skilled enough to mine that.",
            Refusals.Text(new ScreenTexts(static () => ContentSnapshot.Empty), "mining.too_hard", model.Refusals)
        );
    }

    [Fact]
    public void Refusal_wire_codes_do_not_depend_on_registration_order()
    {
        var first = new GameBuilder().Add<AlphaModule>().Add<BetaModule>().Build();
        var second = new GameBuilder().Add<BetaModule>().Add<AlphaModule>().Build();

        Assert.Equal(first.Refusals.Entries, second.Refusals.Entries);
        Assert.Equal(first.ContractHash, second.ContractHash);
    }

    private sealed class AlphaModule : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddRefusal("alpha.denied", "alpha.denied", "Alpha denied.");
    }

    private sealed class BetaModule : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddRefusal("beta.denied", "beta.denied", "Beta denied.");
    }
}
