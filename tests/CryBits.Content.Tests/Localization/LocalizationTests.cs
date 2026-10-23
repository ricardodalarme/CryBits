using System.Collections.Immutable;
using CryBits.Content.Localization;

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

    /// <summary>HasKey searches every locale, not only the fallback locale.</summary>
    [Fact]
    public void HasKey_searches_every_locale()
    {
        var set = CreateSet(
            "en",
            CreateCatalog("en", ("greeting", "Hello")),
            CreateCatalog("pt", ("farewell", "Adeus")));

        Assert.True(set.HasKey(new LocalizationKey("greeting")));
        Assert.True(set.HasKey(new LocalizationKey("farewell")));
        Assert.False(set.HasKey(new LocalizationKey("absent")));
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
