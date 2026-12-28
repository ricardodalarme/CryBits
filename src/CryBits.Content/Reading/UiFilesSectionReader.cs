using System.Collections.Immutable;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the compiler's client-only Gum interface files section.
/// </summary>
/// <remarks>
/// <para>
/// Each entry is a project-relative path and its exact bytes. Paths are stored in ordinal order, use
/// forward slashes, are non-empty and cannot escape the interface folder. The bytes are preserved
/// exactly, because Gum owns their interpretation.
/// </para>
/// </remarks>
public static class UiFilesSectionReader
{
    private const uint UiFilesMagic = 0x46495543; // "CUIF"

    /// <summary>Decodes the interface files section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The files in ascending path order.</returns>
    /// <exception cref="InvalidDataException">The payload is not a canonical interface files section.</exception>
    public static ImmutableArray<ContentUiFile> Read(ReadOnlySpan<byte> payload)
    {
        try
        {
            var reader = new SectionPayloadReader(payload);
            reader.ReadHeader(UiFilesMagic, "interface files");
            var count = reader.ReadUInt32();
            reader.EnsureCount(count, 6);
            var builder = ImmutableArray.CreateBuilder<ContentUiFile>(checked((int)count));
            string? previous = null;

            for (var index = 0; index < count; index++)
            {
                var path = reader.ReadString();
                if (
                    string.IsNullOrEmpty(path)
                    || path.StartsWith('/', StringComparison.Ordinal)
                    || path.Contains('\\', StringComparison.Ordinal)
                    || path.Split('/').Any(static part => part is "" or "." or "..")
                )
                {
                    throw new SectionDecodeException(
                        $"The interface file path '{path}' is not a clean relative path.",
                        reader.Offset
                    );
                }

                if (previous is not null && string.CompareOrdinal(previous, path) >= 0)
                {
                    throw new SectionDecodeException(
                        "The interface files are duplicated or not in canonical path order.",
                        reader.Offset
                    );
                }

                previous = path;
                builder.Add(new ContentUiFile(path, reader.ReadBlobCopy()));
            }

            reader.EnsureEnd();
            return builder.MoveToImmutable();
        }
        catch (SectionDecodeException exception)
        {
            throw new InvalidDataException(exception.Message, exception);
        }
    }
}
