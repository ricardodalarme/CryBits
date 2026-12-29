using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Maps;
using CryBits.Content.Tests.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Tests.Maps;

/// <summary>Verifies NPC placement respawn semantics.</summary>
public sealed class NpcPlacementTests
{
    /// <summary>A placement defaults to inheriting the definition respawn delay.</summary>
    [Fact]
    public void Default_placement_inherits_the_definition()
    {
        var placement = new NpcPlacement(DefinitionTestData.NpcId, new TilePosition(3, 4));

        Assert.True(placement.InheritsRespawn);
        Assert.Equal(-1, placement.RespawnSeconds);
        Assert.Equal(DefinitionTestData.NpcId, placement.Npc);
        Assert.Equal(new TilePosition(3, 4), placement.Position);
    }

    /// <summary>-1 resolves to the NPC definition value.</summary>
    [Fact]
    public void Inherited_respawn_resolves_from_the_definition()
    {
        var definition = DefinitionTestData.CreateNpc();
        var placement = new NpcPlacement(DefinitionTestData.NpcId, new TilePosition(3, 4));

        Assert.Equal(30, definition.RespawnSeconds);
        Assert.Equal(30, placement.ResolveRespawnSeconds(definition));
    }

    /// <summary>Zero and positive overrides win over the definition.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(45)]
    [InlineData(int.MaxValue)]
    public void Non_negative_override_wins(int respawnSeconds)
    {
        var definition = DefinitionTestData.CreateNpc();
        var placement = new NpcPlacement(DefinitionTestData.NpcId, TilePosition.Zero, respawnSeconds);

        Assert.False(placement.InheritsRespawn);
        Assert.Equal(respawnSeconds, placement.RespawnSeconds);
        Assert.Equal(respawnSeconds, placement.ResolveRespawnSeconds(definition));
    }

    /// <summary>Values below -1 are rejected.</summary>
    [Theory]
    [InlineData(-2)]
    [InlineData(int.MinValue)]
    public void Values_below_minus_one_are_rejected(int respawnSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new NpcPlacement(DefinitionTestData.NpcId, TilePosition.Zero, respawnSeconds)
        );
    }

    /// <summary>Resolving without a definition is a programmer error.</summary>
    [Fact]
    public void Resolve_requires_a_definition()
    {
        var placement = new NpcPlacement(DefinitionTestData.NpcId, TilePosition.Zero);

        Assert.Throws<ArgumentNullException>(() => placement.ResolveRespawnSeconds(null!));
    }

    /// <summary>Resolving against a different NPC definition is rejected.</summary>
    [Fact]
    public void Resolve_rejects_a_definition_with_a_different_identity()
    {
        var otherId = new ContentId<NpcDefinition>(Guid.Parse("33333333-3333-3333-3333-333333333334"));
        var placement = new NpcPlacement(DefinitionTestData.NpcId, new TilePosition(2, 3));
        var definition = DefinitionTestData.CreateNpc(otherId);

        var exception = Assert.Throws<ArgumentException>(() => placement.ResolveRespawnSeconds(definition));
        Assert.Equal("definition", exception.ParamName);
    }

    /// <summary>Resolving still works when the override is explicit and the identities match.</summary>
    [Fact]
    public void Resolve_accepts_the_matching_definition()
    {
        var placement = new NpcPlacement(DefinitionTestData.NpcId, TilePosition.Zero, 12);
        var definition = DefinitionTestData.CreateNpc();

        Assert.Equal(12, placement.ResolveRespawnSeconds(definition));
    }

    /// <summary>Placements compare by value.</summary>
    [Fact]
    public void Placements_compare_by_value()
    {
        var first = new NpcPlacement(DefinitionTestData.NpcId, new TilePosition(1, 2), 5);
        var second = new NpcPlacement(DefinitionTestData.NpcId, new TilePosition(1, 2), 5);
        var other = new NpcPlacement(DefinitionTestData.NpcId, new TilePosition(1, 2), 6);

        Assert.Equal(first, second);
        Assert.NotEqual(first, other);
    }
}
