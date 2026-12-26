using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Contracts.Components;
using CryBits.Simulation.Ecs;

namespace CryBits.Simulation.Tests.Buffers;

/// <summary>A command payload used by the buffer tests.</summary>
internal readonly record struct BufferPing(int Value);

/// <summary>A second command payload used by the buffer tests.</summary>
internal readonly record struct BufferPong(int Value);

/// <summary>An event payload used by the buffer tests.</summary>
internal readonly record struct BufferTickEvent(int Value);

/// <summary>A second event payload used by the buffer tests.</summary>
internal readonly record struct BufferPhaseEvent(int Value);

/// <summary>Shared fixtures for the buffer tests.</summary>
internal static class BufferTestKit
{
    /// <summary>The zone identity every buffer context belongs to.</summary>
    internal static readonly ZoneId Zone = new(Guid.Parse("1b2c3d4e-5f60-4718-9a1b-2c3d4e5f6071"));

    /// <summary>The content revision every buffer context pins.</summary>
    internal static readonly ContentRevision Revision = new(Guid.Parse("2c3d4e5f-6071-4829-8b2c-3d4e5f607182"));

    /// <summary>The world seed every buffer context derives its streams from.</summary>
    internal const ulong WorldSeed = 7331UL;

    /// <summary>The content snapshot whose revision matches the tick context of every buffer test.</summary>
    internal static readonly ContentSnapshot Content = ContentSnapshot.Empty.WithRevision(Revision);

    /// <summary>Creates a world with the component types the buffer tests use.</summary>
    internal static World NewWorld()
    {
        var world = new World();
        world.Components.Register<Position>(ComponentId.Position);
        world.Components.Register<VitalPools>(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>());
        world.Components.Register<BufferPing>(200);
        world.Components.Register<BufferPong>(201);
        return world;
    }

    /// <summary>Creates a deterministic, non-empty entity key.</summary>
    internal static EntityKey Key(int value) => new(new Guid((uint)value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
}
