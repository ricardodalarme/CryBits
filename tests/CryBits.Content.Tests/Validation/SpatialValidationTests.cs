using System.Collections.Immutable;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Math;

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
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}")
        );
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
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/spawn/7")
        );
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
                    new WarpTarget(ValidationTestData.SecondMapId, new TilePosition(99, 99), Direction.Up)
                ),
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
            ValidationTestData.CreateSnapshotWithFirstMap(ValidationTestData.CreateFirstDefinition(), chunks)
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidChunk,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/5,5")
        );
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
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/spawn/1")
        );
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
                    new WarpTarget(
                        ValidationTestData.SecondMapId,
                        ValidationTestData.SecondMapBlockedTile,
                        Direction.Up
                    )
                ),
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
            FormattableString.Invariant($"class/{ValidationTestData.ClassId.Value:D}")
        );
    }

    /// <summary>A tile attribute whose spawn mirror disagrees with its tile is reported.</summary>
    [Fact]
    public void Attribute_spawn_mirror_mismatch_is_reported()
    {
        var tile = new TilePosition(10, 10);
        var localIndex = TileGeometry.LocalIndex(TileGeometry.LocalX(tile), TileGeometry.LocalY(tile));

        var attributes = ImmutableDictionary<int, TileAttribute>.Empty.Add(
            localIndex,
            new TileAttribute { Spawn = new SpawnPoint(2, new TilePosition(11, 11), Direction.Down, SpawnKind.Player) }
        );

        var chunks = new[]
        {
            ValidationTestData.CreateChunk(new ChunkCoord(0, 0), [ValidationTestData.FirstMapBlockedTile], attributes),
        };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshotWithFirstMap(ValidationTestData.CreateFirstDefinition(), chunks)
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidAttribute,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/chunk/0,0")
        );
    }

    /// <summary>Stairs that touch no bridge, and a bridge no stairs touch, are warned about.</summary>
    [Fact]
    public void Stairs_to_nowhere_and_a_bridge_without_stairs_are_warned_about()
    {
        var attributes = ImmutableDictionary<int, TileAttribute>
            .Empty.Add(TileGeometry.LocalIndex(3, 3), new TileAttribute { Stairs = true })
            .Add(TileGeometry.LocalIndex(8, 3), new TileAttribute { Bridge = true });
        var chunks = new[]
        {
            ValidationTestData.CreateChunk(new ChunkCoord(0, 0), [ValidationTestData.FirstMapBlockedTile], attributes),
        };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshotWithFirstMap(ValidationTestData.CreateFirstDefinition(), chunks)
        );

        var source = FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}");
        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.StairsToNowhere,
            DiagnosticSeverity.Warning,
            source
        );
        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.BridgeWithoutStairs,
            DiagnosticSeverity.Warning,
            source
        );
    }

    /// <summary>A blocked attribute marker turns a spawn into a blocked-tile diagnostic.</summary>
    [Fact]
    public void Attribute_blocked_marker_blocks_a_spawn()
    {
        var tile = new TilePosition(10, 10);
        var localIndex = TileGeometry.LocalIndex(TileGeometry.LocalX(tile), TileGeometry.LocalY(tile));

        var attributes = ImmutableDictionary<int, TileAttribute>.Empty.Add(
            localIndex,
            new TileAttribute { Blocked = true }
        );

        var chunks = new[]
        {
            ValidationTestData.CreateChunk(new ChunkCoord(0, 0), [ValidationTestData.FirstMapBlockedTile], attributes),
        };

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshotWithFirstMap(ValidationTestData.CreateFirstDefinition(), chunks)
        );

        ValidationAssertions.AssertContains(report, ValidationCodes.BlockedTile);
    }

    /// <summary>A warp source outside the map bounds is reported.</summary>
    [Fact]
    public void Out_of_bounds_warp_source_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Warps =
            [
                new WarpEdge(
                    new TilePosition(64, 5),
                    new WarpTarget(ValidationTestData.SecondMapId, new TilePosition(1, 1), Direction.Up)
                ),
            ],
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.OutOfBounds,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/warp/64,5")
        );
    }

    /// <summary>A class start on a blocked tile is reported.</summary>
    [Fact]
    public void Blocked_class_start_is_reported()
    {
        var definition = ValidationTestData.CreateClass() with
        {
            StartPosition = ValidationTestData.FirstMapBlockedTile,
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshot(classes: [definition]));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.BlockedTile,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"class/{ValidationTestData.ClassId.Value:D}")
        );
    }

    /// <summary>Extreme bounds report their overflow instead of silently skipping chunk checks.</summary>
    [Fact]
    public void Bounds_overflowing_the_chunk_grid_are_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition() with
        {
            Bounds = new TileRect(int.MaxValue - 5, 0, 100, 10),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, []));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidBounds,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}")
        );
    }

    /// <summary>A chunk payload without its manifest entry is reported.</summary>
    [Fact]
    public void Manifest_payload_without_an_entry_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var chunk = ValidationTestData.CreateChunkForDefinition(
            definition,
            new ChunkCoord(0, 0),
            [ValidationTestData.FirstMapBlockedTile]
        );
        var payloads = ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(chunk.Coord, chunk);
        var map = new MapContent(definition, payloads);

        var report = ContentValidator.Validate(
            ValidationTestData.CreateSnapshot(maps: [map, ValidationTestData.CreateSecondMap()])
        );

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidManifest,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}")
        );
    }

    /// <summary>A spawn mirror without an authored spawn point is reported.</summary>
    [Fact]
    public void Unauthored_spawn_mirror_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var baseChunk = ValidationTestData.CreateChunkForDefinition(
            definition,
            new ChunkCoord(0, 0),
            [ValidationTestData.FirstMapBlockedTile]
        );
        var tile = new TilePosition(20, 20);
        var empty = new TileAttribute { Spawn = new SpawnPoint(9, tile, Direction.Down, SpawnKind.Player) };
        var chunk = WithAttribute(baseChunk, tile, empty);

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, [chunk]));

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidAttribute
            && diagnostic.Message.Contains("spawn mirror at 20,20", StringComparison.Ordinal)
        );
    }

    /// <summary>A warp mirror whose target differs from the authored edge is reported.</summary>
    [Fact]
    public void Mismatched_warp_mirror_is_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var baseChunk = ValidationTestData.CreateChunkForDefinition(
            definition,
            new ChunkCoord(0, 0),
            [ValidationTestData.FirstMapBlockedTile]
        );
        var tile = new TilePosition(12, 12);
        var mirror = new TileAttribute
        {
            Warp = new WarpTarget(ValidationTestData.SecondMapId, new TilePosition(2, 2), Direction.Left),
        };
        var chunk = WithAttribute(baseChunk, tile, mirror);

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, [chunk]));

        Assert.Contains(report.Diagnostics, diagnostic =>
            diagnostic.Code == ValidationCodes.InvalidAttribute
            && diagnostic.Message.Contains("warp mirror at 12,12", StringComparison.Ordinal)
        );
    }

    /// <summary>An authored spawn, NPC placement, and warp that have no mirror are reported.</summary>
    [Fact]
    public void Authored_records_without_mirrors_are_reported()
    {
        var definition = ValidationTestData.CreateFirstDefinition();
        var chunks = new[]
        {
            ValidationTestData.CreateChunk(new ChunkCoord(0, 0), [ValidationTestData.FirstMapBlockedTile]),
        };

        var report = ContentValidator.Validate(ValidationTestData.CreateSnapshotWithFirstMap(definition, chunks));

        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidAttribute,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/spawn/1")
        );
        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidAttribute,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/npc/8,8")
        );
        ValidationAssertions.AssertContains(
            report,
            ValidationCodes.InvalidAttribute,
            DiagnosticSeverity.Error,
            FormattableString.Invariant($"map/{ValidationTestData.FirstMapId.Value:D}/warp/12,12")
        );
    }

    private static MapChunk WithAttribute(MapChunk chunk, TilePosition tile, TileAttribute attribute) =>
        new(
            chunk.Coord,
            chunk.Revision,
            chunk.Hash,
            chunk.Ground,
            chunk.Fringe,
            chunk.Collision,
            chunk.Attributes.SetItem(TileGeometry.LocalIndex(tile), attribute)
        );
}
