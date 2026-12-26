using CryBits.Contracts.Modules;
using CryBits.Simulation.Ecs;
using CryBits.Gameplay.Server.Snapshots;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;
using Xunit;

namespace CryBits.Gameplay.Server.Tests.Domain.Snapshots;

/// <summary>A module component saved with the character under its component name.</summary>
[Component("test.saved", Saved = true)]
public readonly record struct SavedSkill(int Level, long Experience);

/// <summary>Covers capture and restore of saved module components through the component registry.</summary>
public sealed class SavedComponentTests
{
    [Fact]
    public void Snapshot_captures_every_saved_component_present_on_the_player()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        world.Components.Register<SavedSkill>(240, "test.saved");
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);
        var handle = DomainTestKit.AddPlayer(world, 1);
        Assert.True(world.Add(handle, new SavedSkill(3, 25)));

        var context = DomainTestKit.Context(world, content, 1);
        system.Execute(in context);

        var snapshot = Assert.Single(sink.Snapshots);
        var section = Assert.Single(snapshot.Sections);
        Assert.Equal("test.saved", section.Name);
        Assert.Equal(ModuleSaveSection.FirstVersion, section.Version);
        Assert.Contains("\"level\":3", section.Data, StringComparison.Ordinal);
        Assert.Contains("\"experience\":25", section.Data, StringComparison.Ordinal);
    }

    [Fact]
    public void A_character_without_the_component_has_no_section()
    {
        var content = DomainTestKit.Content();
        var world = DomainTestKit.NewWorld(content);
        world.Components.Register<SavedSkill>(240, "test.saved");
        var sink = new RecordingSnapshotSink();
        var system = new CharacterSnapshotSystem(sink);
        DomainTestKit.AddPlayer(world, 1);

        var context = DomainTestKit.Context(world, content, 1);
        system.Execute(in context);

        Assert.Empty(Assert.Single(sink.Snapshots).Sections);
    }

    [Fact]
    public void A_saved_section_restores_onto_a_new_entity_and_an_unknown_name_is_ignored()
    {
        var world = new World();
        world.Components.Register<SavedSkill>(240, "test.saved");
        var handle = world.Create(new CryBits.Core.Ids.EntityKey(Guid.Parse("12121212-1212-4212-8212-121212121212")));

        Assert.False(world.Components.TryRestoreSaved(world, handle, CryBits.Core.Time.Tick.Zero, "test.removed", "{\"level\":9}"));
        Assert.False(world.Has<SavedSkill>(handle));

        Assert.True(world.Components.TryRestoreSaved(world, handle, CryBits.Core.Time.Tick.Zero, "test.saved", "{\"level\":4,\"experience\":80}"));
        Assert.Equal(new SavedSkill(4, 80), world.Read<SavedSkill>(handle));
    }
}
