using System.Collections.Immutable;
using System.Text.Json;
using CryBits.Content.Bundles;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Serialization;
using CryBits.Core.Math;

namespace CryBits.Content.Reading;

/// <summary>
/// The maps section of a bundle: each map's record as <see cref="ContentJson"/> writes it, then its tile chunks
/// as <see cref="MapChunkCodec"/> writes them. A field added to a map record is in the bundle without further code.
/// </summary>
public static class MapSection
{
    private const uint Magic = 0x50414D43; // "CMAP"
    private const ushort Version = 6;

    /// <summary>Encodes the maps in identity order and their chunks in coordinate order.</summary>
    /// <param name="maps">The maps.</param>
    /// <param name="vocabulary">The effects and conditions the maps may name.</param>
    public static byte[] Write(MapCatalog maps, ContentVocabulary vocabulary)
    {
        ArgumentNullException.ThrowIfNull(maps);
        var writer = new SectionWriter(4096);
        writer.WriteUInt32(Magic);
        writer.WriteUInt16(Version);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)maps.Count));
        foreach (var map in maps.All)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(map.Definition, ContentJson.Options(vocabulary));
            writer.WriteUInt32(checked((uint)json.Length));
            writer.WriteBytes(json);
            writer.WriteUInt32(checked((uint)map.Chunks.Count));
            foreach (
                var chunk in map
                    .Chunks.Values.OrderBy(static found => found.Coord.X)
                    .ThenBy(static found => found.Coord.Y)
            )
            {
                var payload = MapChunkCodec.Encode(chunk);
                writer.WriteUInt32(checked((uint)payload.Length));
                writer.WriteBytes(payload);
            }
        }

        return writer.ToArray();
    }

    internal static MapCatalog Read(ReadOnlySpan<byte> payload, ContentVocabulary vocabulary)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(Magic, "maps", Version);
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 8);
        var maps = new List<MapContent>(checked((int)count));
        try
        {
            for (var i = 0; i < count; i++)
            {
                maps.Add(ReadMap(ref reader, vocabulary));
            }

            reader.EnsureEnd();
            return new MapCatalog(maps);
        }
        catch (Exception exception)
            when (exception is JsonException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            // A record refuses a value it cannot hold, and a catalog refuses a repeated id.
            throw new SectionDecodeException(exception.Message, reader.Offset);
        }
    }

    private static MapContent ReadMap(ref SectionPayloadReader reader, ContentVocabulary vocabulary)
    {
        var definition = JsonSerializer.Deserialize<MapDefinition>(reader.ReadBlob(), ContentJson.Options(vocabulary))
            ?? throw new SectionDecodeException("A map is missing.", reader.Offset);
        if (definition.Id.IsEmpty || definition.Zone.Value == Guid.Empty)
        {
            throw new SectionDecodeException("A map or zone identity is empty.", reader.Offset);
        }

        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 4);
        var chunks = ImmutableDictionary.CreateBuilder<ChunkCoord, MapChunk>();
        var entries = new List<ChunkEntry>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var chunk = MapChunkCodec.Decode(reader.ReadBlob());
            if (chunk.Revision != definition.Revision)
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant(
                        $"A chunk payload revision {chunk.Revision} differs from its map revision {definition.Revision}."
                    ),
                    reader.Offset
                );
            }

            if (!chunks.TryAdd(chunk.Coord, chunk))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The chunk '{chunk.Coord.X},{chunk.Coord.Y}' is duplicated."),
                    reader.Offset
                );
            }

            entries.Add(new ChunkEntry(chunk.Coord, chunk.Hash));
        }

        return new MapContent(definition with { Chunks = new ChunkIndex(entries) }, chunks.ToImmutable());
    }
}
