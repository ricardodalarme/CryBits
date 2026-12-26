using CryBits.Contracts.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Replication;

/// <summary>A value an owner was sent in parts, kept until the client confirms it.</summary>
/// <param name="Component">The component number.</param>
/// <param name="Value">The value the client holds once it applies the snapshot.</param>
/// <param name="Parts">The parts the snapshot carried as changes; zero when it carried the whole value.</param>
internal readonly record struct SentValue(ushort Component, object Value, ulong Parts);

/// <summary>What one observer's client holds of its own components that travel in parts.</summary>
internal interface ISentBaselines
{
    /// <summary>The last value the client confirmed, and the parts sent since.</summary>
    bool TryGetBaseline(ushort component, out object value, out ulong unconfirmed);
}

/// <summary>One component clients receive: who gets it and how it is written.</summary>
internal abstract class SentComponent(ushort id, Audience audience)
{
    public ushort Id => id;

    public Audience Audience => audience;

    /// <summary>Writes the component of one entity when it has something to send.</summary>
    public abstract void Write(
        in ViewContext context,
        ClientViews views,
        ISentBaselines? baselines,
        SnapshotComponentSetWriter set,
        List<SentValue> sent);

    /// <summary>The components of a game that clients receive, in number order.</summary>
    public static SentComponent[] Of(GameModel game)
    {
        var visitor = new Collector(game);
        game.VisitComponents(visitor);
        return [.. visitor.Components.OrderBy(static component => component.Id)];
    }

    private sealed class Collector(GameModel game) : IComponentVisitor
    {
        public List<SentComponent> Components { get; } = [];

        public void Component<T>(string name, ushort number)
            where T : unmanaged
        {
            if (game.OwnerComponents.Contains(number))
            {
                Components.Add(new Typed<T>(number, Audience.Owner));
            }
            else if (game.PublicComponents.Contains(number))
            {
                Components.Add(new Typed<T>(number, Audience.Everyone));
            }
        }
    }

    private sealed class Typed<T>(ushort id, Audience audience) : SentComponent(id, audience)
        where T : unmanaged
    {
        public override void Write(
            in ViewContext context,
            ClientViews views,
            ISentBaselines? baselines,
            SnapshotComponentSetWriter set,
            List<SentValue> sent)
        {
            T value;
            if (views.Of<T>() is { } view)
            {
                if (view(in context) is not { } seen)
                {
                    return;
                }

                value = seen;
            }
            else if (context.Zone.World.Components.TryGet<T>(out var column) && column.Has(context.Entity))
            {
                value = column.Read(context.Entity);
            }
            else
            {
                return;
            }

            var wire = ClientWire<T>.Instance;
            value = wire.See(value);

            // Only the owner's own components are remembered: others are few and small.
            var parts = ulong.MaxValue;
            ulong carried = 0;
            if (wire.SendsChanges && context.IsOwner)
            {
                if (baselines is not null && baselines.TryGetBaseline(Id, out var held, out var unconfirmed))
                {
                    parts = carried = wire.Changes((T)held, in value) | unconfirmed;
                }

                sent.Add(new SentValue(Id, value, carried));
            }

            wire.Write(set.BeginBody(), in value, parts);
            set.EndBody(Id);
        }
    }
}
