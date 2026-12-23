using System.Collections.Immutable;
using CryBits.Content.Catalogs;

namespace CryBits.Content.Reading;

/// <summary>Decodes the section that carries the definitions modules add.</summary>
internal static class ModuleDefinitionsSectionReader
{
    private const uint Magic = 0x46444D43; // "CMDF"

    internal static ImmutableArray<ModuleDefinitionDocument> Read(ReadOnlySpan<byte> payload)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(Magic, "module definitions");
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 8);
        var documents = ImmutableArray.CreateBuilder<ModuleDefinitionDocument>(checked((int)count));
        for (var index = 0; index < count; index++)
        {
            var type = reader.ReadString();
            var file = reader.ReadString();
            documents.Add(new ModuleDefinitionDocument(type, file, [.. reader.ReadBlob()]));
        }

        reader.EnsureEnd();
        return documents.MoveToImmutable();
    }
}
