using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Contracts.Tests.Modules;

/// <summary>What a game may declare as seen by clients.</summary>
public sealed class SeenComponentTests
{
    [Fact]
    public void A_seen_component_with_a_handle_needs_a_client_form()
    {
        var builder = new GameBuilder().Add(new Declares<Aim>());

        var failure = Assert.Throws<ModuleException>(builder.Build);

        Assert.Contains("mygame.aim", failure.Message, StringComparison.Ordinal);
        Assert.Contains("IClientForm", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_handle_inside_a_nested_struct_counts()
    {
        var builder = new GameBuilder().Add(new Declares<Guarded>());

        Assert.Throws<ModuleException>(builder.Build);
    }

    [Fact]
    public void A_client_form_or_a_component_nobody_sees_may_hold_a_handle()
    {
        _ = new GameBuilder().Add(new Declares<HiddenAim>()).Add(new Declares<ClearedAim>()).Build();
    }

    [Fact]
    public void An_explicitly_implemented_client_form_is_applied()
    {
        var sent = ClientWire<QuietAim>.Instance.See(new QuietAim(7));

        Assert.Equal(0, sent.Shots);
    }

    private sealed class Declares<T> : IGameModule
        where T : unmanaged
    {
        public void Configure(GameBuilder game) => game.AddComponent<T>();
    }

    [Component("mygame.aim", SeenBy = Audience.Everyone)]
    private readonly record struct Aim(EntityHandle Target);

    [Component("mygame.guarded", SeenBy = Audience.Owner)]
    private readonly record struct Guarded(Aim Inner);

    [Component("mygame.hidden_aim")]
    private readonly record struct HiddenAim(EntityHandle Target);

    [Component("mygame.cleared_aim", SeenBy = Audience.Everyone)]
    private readonly record struct ClearedAim(EntityHandle Target) : IClientForm<ClearedAim>
    {
        public static ClearedAim ForClients(ClearedAim value) => default;
    }

    private readonly record struct QuietAim(int Shots) : IClientForm<QuietAim>
    {
        static QuietAim IClientForm<QuietAim>.ForClients(QuietAim value) => default;
    }
}
