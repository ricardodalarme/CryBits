using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Rules;

namespace CryBits.Content.Tests.Catalogs;

/// <summary>The content schema version follows the content types.</summary>
public sealed class ContentFingerprintTests
{
    private sealed record Before(int Damage);

    private sealed record After(int Damage, int Range);

    [Fact]
    public void A_new_field_changes_the_fingerprint()
    {
        Assert.NotEqual(ContentFingerprint.Of(typeof(Before)), ContentFingerprint.Of(typeof(After)));
        Assert.Contains("Range:System.Int32", ContentFingerprint.Describe(typeof(After)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(ItemDefinition))]
    [InlineData(typeof(QuestDefinition))]
    [InlineData(typeof(Effect))]
    [InlineData(typeof(Condition))]
    [InlineData(typeof(EventCommand))]
    [InlineData(typeof(SayCommand))]
    [InlineData(typeof(MapContent))]
    [InlineData(typeof(MapTile))]
    [InlineData(typeof(AssetDescriptor))]
    [InlineData(typeof(CombatRules))]
    public void The_current_version_covers(Type type) =>
        Assert.Contains(
            type.FullName + "{",
            ContentFingerprint.Describe(typeof(ContentSnapshot)),
            StringComparison.Ordinal
        );

    [Fact]
    public void Every_subtype_of_a_content_base_type_is_covered()
    {
        var shape = ContentFingerprint.Describe(typeof(ContentSnapshot));
        Type[] bases = [typeof(Effect), typeof(Condition), typeof(EventCommand)];
        var missing = typeof(ContentSnapshot)
            .Assembly.GetTypes()
            .Where(type => bases.Any(root => root.IsAssignableFrom(type)))
            .Where(type => !shape.Contains(type.FullName + "{", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void The_current_version_is_the_fingerprint_of_the_snapshot() =>
        Assert.Equal(ContentFingerprint.Of(typeof(ContentSnapshot)), ContentSchemaVersion.Current.Value);
}
