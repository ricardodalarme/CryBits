using CryBits.Content.Localization;
using System.Collections.Immutable;

namespace CryBits.Content.Tests.Localization;

/// <summary>Verifies localized lookup and the documented fallback order.</summary>
public sealed class LocalizationTests
{
    /// <summary>The requested locale takes precedence over the fallback locale.</summary>
    [Fact]
    public void Requested_locale_wins()
    {
        var set = CreateSet(
            "en",
            CreateCatalog("en", ("greeting", "Hello")),
            CreateCatalog("pt", ("greeting", "Ola")));

        Assert.Equal("Ola", set.Get(new LocalizationKey("greeting"), "pt"));
    }

    /// <summary>The fallback locale is used when the requested locale misses the key.</summary>
    [Fact]
    public void Fallback_locale_is_used_when_requested_locale_misses()
    {
        var set = CreateSet(
            "en",
            CreateCatalog("en", ("greeting", "Hello")),
            CreateCatalog("pt", ("farewell", "Adeus")));

        Assert.Equal("Hello", set.Get(new LocalizationKey("greeting"), "pt"));
        Assert.Equal("Hello", set.Get(new LocalizationKey("greeting"), "fr"));
    }

    /// <summary>The key text is returned when no locale defines the key.</summary>
    [Fact]
    public void Key_text_is_returned_when_no_locale_defines_it()
    {
        var set = CreateSet("en", CreateCatalog("en", ("greeting", "Hello")));
        var missing = new LocalizationKey("missing.key");

        Assert.Equal("missing.key", set.Get(missing));
        Assert.Equal("missing.key", set.Get(missing, "pt"));
        Assert.Equal("missing.key", LocalizationSet.Empty.Get(missing));
    }

    /// <summary>The parameterless getter resolves against the fallback locale.</summary>
    [Fact]
    public void Get_uses_fallback_locale()
    {
        var set = CreateSet("pt", CreateCatalog("pt", ("greeting", "Ola")));

        Assert.Equal("Ola", set.Get(new LocalizationKey("greeting")));
    }

    /// <summary>TryGet distinguishes a resolved value from a missing key.</summary>
    [Fact]
    public void TryGet_reports_missing_keys()
    {
        var set = CreateSet("en", CreateCatalog("en", ("greeting", "Hello")));

        Assert.True(set.TryGet(new LocalizationKey("greeting"), out var found));
        Assert.Equal("Hello", found);

        Assert.False(set.TryGet(new LocalizationKey("absent"), out var missing));
        Assert.Null(missing);
    }

    /// <summary>HasKey is scoped to the fallback locale.</summary>
    [Fact]
    public void HasKey_is_fallback_scoped()
    {
        var set = CreateSet(
            "en",
            CreateCatalog("en", ("greeting", "Hello")),
            CreateCatalog("pt", ("farewell", "Adeus")));

        Assert.True(set.HasKey(new LocalizationKey("greeting")));
        Assert.False(set.HasKey(new LocalizationKey("farewell")));
        Assert.False(set.HasKey(new LocalizationKey("absent")));
    }

    /// <summary>ContainsInLocale checks one locale only and applies no fallback.</summary>
    [Fact]
    public void ContainsInLocale_checks_one_locale()
    {
        var set = CreateSet(
            "en",
            CreateCatalog("en", ("greeting", "Hello")),
            CreateCatalog("pt", ("farewell", "Adeus")));

        Assert.True(set.ContainsInLocale(new LocalizationKey("farewell"), "pt"));
        Assert.False(set.ContainsInLocale(new LocalizationKey("farewell"), "en"));
        Assert.False(set.ContainsInLocale(new LocalizationKey("greeting"), "pt"));
        Assert.False(set.ContainsInLocale(new LocalizationKey("greeting"), "fr"));
        Assert.Throws<ArgumentNullException>(
            () => set.ContainsInLocale(new LocalizationKey("greeting"), null!));
    }

    /// <summary>A non-empty set must define a catalog for its fallback locale.</summary>
    [Fact]
    public void Set_rejects_missing_fallback_locale()
    {
        Assert.Throws<ArgumentException>(() =>
            _ = CreateSet("fr", CreateCatalog("en", ("greeting", "Hello"))));

        var empty = new LocalizationSet(ImmutableDictionary<string, LocalizationCatalog>.Empty, "fr");
        Assert.Equal("fr", empty.FallbackLocale);
        Assert.Empty(empty.SortedLocales);
    }

    /// <summary>Null and empty key text normalize to the same value and hash equally.</summary>
    [Fact]
    public void Key_normalizes_null_and_empty()
    {
        var fromNull = new LocalizationKey(null);
        var fromEmpty = new LocalizationKey(string.Empty);
        var fromDefault = default(LocalizationKey);

        Assert.Equal(LocalizationKey.Empty, fromNull);
        Assert.Equal(LocalizationKey.Empty, fromEmpty);
        Assert.Equal(fromDefault, fromEmpty);
        Assert.True(fromNull == fromEmpty);
        Assert.Equal(fromNull.GetHashCode(), fromEmpty.GetHashCode());
        Assert.Equal(fromDefault.GetHashCode(), fromEmpty.GetHashCode());
        Assert.Equal(string.Empty, fromNull.Value);
        Assert.NotNull(fromNull.Value);
    }

    /// <summary>Keys compare by ordinal text order.</summary>
    [Fact]
    public void Key_compares_ordinally()
    {
        var lower = new LocalizationKey("a.key");
        var higher = new LocalizationKey("b.key");
        var same = new LocalizationKey("a.key");

        Assert.True(lower.CompareTo(higher) < 0);
        Assert.True(higher.CompareTo(lower) > 0);
        Assert.Equal(0, lower.CompareTo(same));
        Assert.True(LocalizationKey.Empty.CompareTo(lower) < 0);
    }

    /// <summary>A catalog exposes keys and entries in deterministic key order.</summary>
    [Fact]
    public void Catalog_sorted_iteration_is_deterministic()
    {
        var catalog = CreateCatalog(
            "en",
            ("z.key", "Z"),
            ("a.key", "A"),
            ("m.key", "M"));

        Assert.Equal(
            new[]
            {
                new LocalizationKey("a.key"),
                new LocalizationKey("m.key"),
                new LocalizationKey("z.key"),
            },
            catalog.SortedKeys.ToArray());

        Assert.Equal(
            new[]
            {
                new LocalizationKey("a.key"),
                new LocalizationKey("m.key"),
                new LocalizationKey("z.key"),
            },
            catalog.EntriesSortedByKey.Select(entry => entry.Key).ToArray());

        Assert.Equal(
            new[] { "A", "M", "Z" },
            catalog.EntriesSortedByKey.Select(entry => entry.Value).ToArray());
    }

    /// <summary>The set exposes locale codes in ordinal order.</summary>
    [Fact]
    public void Set_sorted_locales_are_ordinal()
    {
        var set = CreateSet(
            "en",
            CreateCatalog("pt-BR", ("greeting", "Ola")),
            CreateCatalog("en", ("greeting", "Hello")),
            CreateCatalog("de", ("greeting", "Hallo")));

        Assert.Equal(new[] { "de", "en", "pt-BR" }, set.SortedLocales.ToArray());
    }

    /// <summary>
    /// A null and an empty key are the same key and resolve through fallback without throwing.
    /// </summary>
    [Fact]
    public void Null_and_empty_keys_resolve_as_one_key()
    {
        var set = CreateSet("en", CreateCatalog("en", (string.Empty, "Empty")));
        var nullKey = new LocalizationKey(null);

        Assert.True(set.HasKey(nullKey));
        Assert.Equal("Empty", set.Get(nullKey));
        Assert.Equal("Empty", set.Get(default, "pt"));
        Assert.Equal("Empty", set.TryGet(nullKey, "unknown", out var found) ? found : "<missing>");
    }

    /// <summary>A catalog exposes its locale entries.</summary>
    [Fact]
    public void Catalog_exposes_entries()
    {
        var catalog = CreateCatalog("en", ("greeting", "Hello"), ("farewell", "Bye"));

        Assert.Equal("en", catalog.Locale);
        Assert.Equal(2, catalog.Count);
        Assert.True(catalog.Contains(new LocalizationKey("greeting")));
        Assert.False(catalog.Contains(new LocalizationKey("absent")));
        Assert.Equal("Bye", catalog.Get(new LocalizationKey("farewell")));
        Assert.Throws<KeyNotFoundException>(() => catalog.Get(new LocalizationKey("absent")));
    }

    /// <summary>A catalog rejects an invalid locale and null entries.</summary>
    [Fact]
    public void Catalog_rejects_invalid_arguments()
    {
        Assert.Throws<ArgumentNullException>(() =>
            _ = new LocalizationCatalog(null!, ImmutableDictionary<LocalizationKey, string>.Empty));
        Assert.Throws<ArgumentException>(() =>
            _ = new LocalizationCatalog(" ", ImmutableDictionary<LocalizationKey, string>.Empty));
        Assert.Throws<ArgumentNullException>(() => _ = new LocalizationCatalog("en", null!));
    }

    /// <summary>The set rejects a catalog whose locale does not match its key.</summary>
    [Fact]
    public void Set_rejects_locale_key_mismatch()
    {
        var locales = ImmutableDictionary<string, LocalizationCatalog>.Empty
            .Add("en", CreateCatalog("pt", ("greeting", "Ola")));

        Assert.Throws<ArgumentException>(() => _ = new LocalizationSet(locales, "en"));
    }

    /// <summary>The set rejects a null or empty fallback locale.</summary>
    [Fact]
    public void Set_rejects_invalid_fallback_locale()
    {
        Assert.Throws<ArgumentNullException>(() =>
            _ = new LocalizationSet(ImmutableDictionary<string, LocalizationCatalog>.Empty, null!));
        Assert.Throws<ArgumentException>(() =>
            _ = new LocalizationSet(ImmutableDictionary<string, LocalizationCatalog>.Empty, " "));
        Assert.Throws<ArgumentNullException>(() => _ = new LocalizationSet(null!, "en"));
    }

    /// <summary>A localization key reports emptiness and formats as its text.</summary>
    [Fact]
    public void Key_reports_emptiness()
    {
        var key = new LocalizationKey("item.potion.name");

        Assert.False(key.IsEmpty);
        Assert.Equal("item.potion.name", key.ToString());
        Assert.Equal("item.potion.name", key.Value);
        Assert.True(LocalizationKey.Empty.IsEmpty);
        Assert.True(new LocalizationKey(null!).IsEmpty);
        Assert.Equal(string.Empty, new LocalizationKey(null!).ToString());
    }

    private static LocalizationCatalog CreateCatalog(
        string locale,
        params (string Key, string Value)[] entries)
    {
        var builder = ImmutableDictionary.CreateBuilder<LocalizationKey, string>();
        foreach (var (key, value) in entries)
        {
            builder.Add(new LocalizationKey(key), value);
        }

        return new LocalizationCatalog(locale, builder.ToImmutable());
    }

    private static LocalizationSet CreateSet(string fallbackLocale, params LocalizationCatalog[] catalogs)
    {
        var builder = ImmutableDictionary.CreateBuilder<string, LocalizationCatalog>();
        foreach (var catalog in catalogs)
        {
            builder.Add(catalog.Locale, catalog);
        }

        return new LocalizationSet(builder.ToImmutable(), fallbackLocale);
    }
}
