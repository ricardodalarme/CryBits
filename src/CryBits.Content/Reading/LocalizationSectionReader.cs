using System.Collections.Immutable;
using CryBits.Content.Localization;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the compiler's localization section into a <see cref="LocalizationSet"/>.
/// </summary>
/// <remarks>
/// The reader mirrors <c>ContentSectionWriters.WriteLocalization</c>. Locale codes and keys are decoded
/// exactly as written; duplicate locales and duplicate keys inside one locale are malformed because the
/// writer can never produce them.
/// </remarks>
internal static class LocalizationSectionReader
{
    private const uint LocalizationMagic = 0x434F4C43; // "CLOC"

    /// <summary>Decodes the localization section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <returns>The decoded localization set.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical localization section.</exception>
    internal static LocalizationSet Read(ReadOnlySpan<byte> payload)
    {
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(LocalizationMagic, "localization");

        var fallbackLocale = reader.ReadString();
        if (string.IsNullOrWhiteSpace(fallbackLocale))
        {
            throw new SectionDecodeException("The localization fallback locale is blank.", reader.Offset);
        }

        var localeCount = reader.ReadUInt32();
        reader.EnsureCount(localeCount, 6);
        var locales = ImmutableDictionary.CreateBuilder<string, LocalizationCatalog>(StringComparer.Ordinal);

        for (var i = 0; i < localeCount; i++)
        {
            var locale = reader.ReadString();
            var entryCount = reader.ReadUInt32();
            reader.EnsureCount(entryCount, 4);
            var entries = ImmutableDictionary.CreateBuilder<LocalizationKey, string>();

            for (var entry = 0; entry < entryCount; entry++)
            {
                var key = new LocalizationKey(reader.ReadString());
                var value = reader.ReadString();
                try
                {
                    entries.Add(key, value);
                }
                catch (ArgumentException)
                {
                    throw new SectionDecodeException(
                        FormattableString.Invariant($"The localization locale '{locale}' repeats a key."),
                        reader.Offset
                    );
                }
            }

            try
            {
                locales.Add(locale, new LocalizationCatalog(locale, entries.ToImmutable()));
            }
            catch (ArgumentException exception)
            {
                throw new SectionDecodeException(exception.Message, reader.Offset);
            }
        }

        reader.EnsureEnd();

        try
        {
            return new LocalizationSet(locales.ToImmutable(), fallbackLocale);
        }
        catch (ArgumentException exception)
        {
            throw new SectionDecodeException(exception.Message, payload.Length);
        }
    }
}
