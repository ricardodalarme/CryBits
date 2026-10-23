using CryBits.Content.Maps;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Tests.Validation;

/// <summary>Verifies the spatial diagnostic codes.</summary>
public sealed class SpatialValidationTests
{
    /// <summary>A map with a non-positive bound is rejected.</summary>
    [Fact]
    public void Empty_bounds_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with { Bounds = TileRect.Zero };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, []));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.EmptyBounds,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}"));
    }

    /// <summary>A spawn outside the map bounds is reported.</summary>
    [Fact]
    public void Out_of_bounds_spawn_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Spawns = [new SpawnPoint(7, new TilePosition(-1, 5), Direction.Down, SpawnKind.Player)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.OutOfBounds,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/spawn/7"));
    }

    /// <summary>An NPC placement outside the map bounds is reported.</summary>
    [Fact]
    public void Out_of_bounds_npc_placement_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Npcs = [new NpcPlacement(ValidationTestData.NpcId, new TilePosition(64, 10))],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(report, ValidationCodes.OutOfBounds);
    }

    /// <summary>A warp destination outside the target map bounds is reported.</summary>
    [Fact]
    public void Out_of_bounds_warp_destination_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Warps =
            [
                new WarpEdge(
                    new TilePosition(12, 12),
                    new WarpTarget(ValidationTestData.SecondMapId, new TilePosition(99, 99), Direction.Up)),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(report, ValidationCodes.OutOfBounds);
    }

    /// <summary>A chunk outside the map chunk bounds is reported.</summary>
    [Fact]
    public void Chunk_outside_map_bounds_is_reported()
    {
        var chunks = new[] { ValidationTestData.CreateChunk(new ChunkCoord(5, 5)) };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshotWithFirstMap(ValidationTestData.CreateFirstDefinition(), chunks));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidChunk,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/5,5"));
    }

    /// <summary>A spawn on a blocked tile is reported.</summary>
    [Fact]
    public void Blocked_spawn_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Spawns = [new SpawnPoint(1, ValidationTestData.FirstMapBlockedTile, Direction.Down, SpawnKind.Player)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.BlockedTile,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/spawn/1"));
    }

    /// <summary>A blocked NPC placement is reported.</summary>
    [Fact]
    public void Blocked_npc_placement_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Npcs = [new NpcPlacement(ValidationTestData.NpcId, ValidationTestData.FirstMapBlockedTile)],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(report, ValidationCodes.BlockedTile);
    }

    /// <summary>A blocked warp destination is reported.</summary>
    [Fact]
    public void Blocked_warp_destination_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Warps =
            [
                new WarpEdge(
                    new TilePosition(12, 12),
                    new WarpTarget(ValidationTestData.SecondMapId, ValidationTestData.SecondMapBlockedTile, Direction.Up)),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(report, ValidationCodes.BlockedTile);
    }

    /// <summary>A class start tile outside the start map bounds is reported.</summary>
    [Fact]
    public void Class_start_outside_the_start_map_bounds_is_reported()
    {
        var definition = ValidationTestData.CreateClass() with { StartPosition = new TilePosition(-1, 0) };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [definition]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.OutOfBounds,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"class/{ValidationTestData.ClassId.Value:D}"));
    }

    /// <summary>A tile attribute whose spawn mirror disagrees with its tile is reported.</summary>
    [Fact]
    public void Attribute_spawn_mirror_mismatch_is_reported()
    {
        var tile = new TilePosition(10, 10);
        var localIndex = TileGeometry.LocalIndex(
            TileGeometry.LocalX(tile),
            TileGeometry.LocalY(tile));

        var attributes = ImmutableDictionary<int, TileAttribute>.Empty.Add(
            localIndex,
            new TileAttribute
            {
                Spawn = new SpawnPoint(2, new TilePosition(11, 11), Direction.Down, SpawnKind.Player),
            });

        var chunks = new[]
        {
            ValidationTestData.CreateChunk(new ChunkCoord(0, 0), [ValidationTestData.FirstMapBlockedTile], attributes),
        };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshotWithFirstMap(ValidationTestData.CreateFirstDefinition(), chunks));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidAttribute,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/0,0"));
    }

    /// <summary>A blocked attribute marker turns a spawn into a blocked-tile diagnostic.</summary>
    [Fact]
    public void Attribute_blocked_marker_blocks_a_spawn()
    {
        var tile = new TilePosition(10, 10);
        var localIndex = TileGeometry.LocalIndex(
            TileGeometry.LocalX(tile),
            TileGeometry.LocalY(tile));

        var attributes = ImmutableDictionary<int, TileAttribute>.Empty.Add(
            localIndex,
            new TileAttribute { Blocked = true });

        var chunks = new[]
        {
            ValidationTestData.CreateChunk(new ChunkCoord(0, 0), [ValidationTestData.FirstMapBlockedTile], attributes),
        };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshotWithFirstMap(ValidationTestData.CreateFirstDefinition(), chunks));

        ValidationAssertions.AssertContains(report, ValidationCodes.BlockedTile);
    }
}
