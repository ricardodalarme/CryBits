using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;

namespace CryBits.Contracts.Tests.Modules;

[Component("mygame.saved", Saved = true)]
public readonly record struct SavedSkill(int Level);

[Component("mygame.owned", SeenBy = Audience.Owner)]
public readonly record struct OwnedFlag(int Value);

[Component("mygame.plain")]
public readonly record struct PlainValue(int Value);

[Component("mygame.both", Saved = true, SeenBy = Audience.Owner)]
public readonly record struct BothFlags(int Value);

[Component("mygame.flag")]
public readonly record struct Unflagged(int Value);

[Component("mygame.flag", Saved = true)]
public readonly record struct SavedFlag(int Value);

[Component("mygame.flag", SeenBy = Audience.Owner)]
public readonly record struct OwnerFlag(int Value);

[Component("mygame.marker")]
public readonly record struct KindMarker(int Value);

[Component("mygame.trait")]
public readonly record struct KindTrait(int Value);

[Command("mygame.zeta")]
public readonly partial record struct ZetaCommand(int Amount);

[Command("mygame.alpha")]
public readonly partial record struct AlphaCommand(int Amount);

[Command("mygame.middle")]
public readonly partial record struct MiddleCommand(int Amount);

[Event("mygame.zeta")]
public readonly partial record struct ZetaEvent(int Amount);

[Event("mygame.alpha")]
public readonly partial record struct AlphaEvent(int Amount);

public sealed class ModuleModelTests
{
    [Fact]
    public void Saved_and_owner_flags_build_sorted_memberships()
    {
        var model = new GameBuilder()
            .AddComponent<SavedSkill>()
            .AddComponent<OwnedFlag>()
            .AddComponent<PlainValue>()
            .AddComponent<BothFlags>()
            .Build();

        var saved = new[] { model.Components.NumberOf<BothFlags>(), model.Components.NumberOf<SavedSkill>() }
            .Order()
            .ToArray();
        var owned = new[] { model.Components.NumberOf<BothFlags>(), model.Components.NumberOf<OwnedFlag>() }
            .Order()
            .ToArray();

        Assert.Equal(saved, model.SavedComponents.ToArray());
        Assert.Equal(owned, model.OwnerComponents.ToArray());
        Assert.DoesNotContain(model.Components.NumberOf<PlainValue>(), model.SavedComponents);
        Assert.DoesNotContain(model.Components.NumberOf<PlainValue>(), model.OwnerComponents);
    }

    [Fact]
    public void Saved_and_owner_flags_are_part_of_the_contract()
    {
        var plain = new GameBuilder().AddComponent<Unflagged>("mygame.flag").Build();
        var saved = new GameBuilder().AddComponent<SavedFlag>("mygame.flag").Build();
        var owned = new GameBuilder().AddComponent<OwnerFlag>("mygame.flag").Build();

        Assert.NotEqual(plain.ContractHash, saved.ContractHash);
        Assert.NotEqual(plain.ContractHash, owned.ContractHash);
        Assert.NotEqual(saved.ContractHash, owned.ContractHash);
        var plainLine = Assert.Single(plain.Contract);
        Assert.DoesNotContain(" saved", plainLine, StringComparison.Ordinal);
        Assert.DoesNotContain(" owner", plainLine, StringComparison.Ordinal);
        Assert.EndsWith(" saved", Assert.Single(saved.Contract), StringComparison.Ordinal);
        Assert.EndsWith(" owner bytes 4", Assert.Single(owned.Contract), StringComparison.Ordinal);
    }

    [Fact]
    public void Entity_kind_rules_are_independent_of_registration_order()
    {
        var one = new GameBuilder()
            .AddComponent<KindMarker>()
            .AddComponent<KindTrait>()
            .AddEntityKind<KindMarker>(EntityKind.Player, typeof(KindTrait))
            .AddEntityKind<KindTrait>(EntityKind.Effect)
            .Build();
        var two = new GameBuilder()
            .AddComponent<KindTrait>()
            .AddComponent<KindMarker>()
            .AddEntityKind<KindTrait>(EntityKind.Effect)
            .AddEntityKind<KindMarker>(EntityKind.Player, typeof(KindTrait))
            .Build();

        Assert.Equal(one.EntityKinds, two.EntityKinds);
        Assert.Equal(EntityKind.Player, one.EntityKinds[0].Kind);
        Assert.Equal(EntityKind.Effect, one.EntityKinds[1].Kind);
        Assert.True(one.EntityKinds[0].Required.Has(one.Components.NumberOf<KindTrait>()));
    }

    [Fact]
    public void Commands_and_events_are_visited_in_number_order()
    {
        var model = new GameBuilder()
            .AddCommand<ZetaCommand>()
            .AddCommand<AlphaCommand>()
            .AddCommand<MiddleCommand>()
            .AddEvent<ZetaEvent>()
            .AddEvent<AlphaEvent>()
            .Build();

        var commands = new Recorder();
        model.VisitCommands(commands);
        var events = new Recorder();
        model.VisitEvents(events);

        Assert.Equal(
            [typeof(AlphaCommand), typeof(MiddleCommand), typeof(ZetaCommand)],
            commands.Seen.Select(s => s.Type)
        );
        Assert.Equal(commands.Seen.Select(s => s.Number).Order(), commands.Seen.Select(s => s.Number));
        Assert.Equal([typeof(AlphaEvent), typeof(ZetaEvent)], events.Seen.Select(s => s.Type));
        Assert.Equal(events.Seen.Select(s => s.Number).Order(), events.Seen.Select(s => s.Number));
    }

    private sealed class Recorder : IContractVisitor
    {
        public List<(string Name, ushort Number, Type Type)> Seen { get; } = [];

        public void Contract<T>(string name, ushort number)
            where T : struct, IWireContract<T> => Seen.Add((name, number, typeof(T)));
    }
}
