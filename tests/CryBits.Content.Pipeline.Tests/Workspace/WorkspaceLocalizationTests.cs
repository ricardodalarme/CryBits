using CryBits.Content.Pipeline.Session;
using CryBits.Content.Tests;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies locale catalog normalization during materialization.</summary>
public sealed class WorkspaceLocalizationTests
{
    /// <summary>Removing the last entry of the last locale yields the empty localization set.</summary>
    [Fact]
    public void Removing_the_last_entry_drops_the_locale()
    {
        var key = new LocalizationKey("item.only");
        var snapshot = WorkspaceTestData.SnapshotWithLocalization(
            WorkspaceTestData.LocalizationSet("en", ("en", key, "Text")));
        var workspace = new ProjectSession(snapshot);

        workspace.Apply(new SetLocalizationEdit("en", key, Value: null));

        var draft = workspace.BuildDraftSnapshot();
        Assert.Empty(draft.Localization.SortedLocales);
        Assert.Empty(draft.Localization.Locales);
        Assert.False(draft.Localization.TryGet(key, out _));
    }

    /// <summary>A non-fallback locale disappears when its last entry is removed.</summary>
    [Fact]
    public void Removing_the_last_entry_of_a_non_fallback_locale_drops_it()
    {
        var key = new LocalizationKey("item.only");
        var snapshot = WorkspaceTestData.SnapshotWithLocalization(
            WorkspaceTestData.LocalizationSet(
                "en",
                ("en", key, "Text"),
                ("pt-BR", key, "Texto")));
        var workspace = new ProjectSession(snapshot);

        workspace.Apply(new SetLocalizationEdit("pt-BR", key, Value: null));

        var draft = workspace.BuildDraftSnapshot();
        Assert.Equal(["en"], draft.Localization.SortedLocales);
        Assert.True(draft.Localization.ContainsInLocale(key, "en"));
    }

    /// <summary>The fallback catalog stays present while another locale still has text.</summary>
    [Fact]
    public void Empty_fallback_catalog_is_kept_for_a_non_empty_set()
    {
        var key = new LocalizationKey("item.only");
        var snapshot = WorkspaceTestData.SnapshotWithLocalization(
            WorkspaceTestData.LocalizationSet(
                "en",
                ("en", key, "Text"),
                ("pt-BR", key, "Texto")));
        var workspace = new ProjectSession(snapshot);

        workspace.Apply(new SetLocalizationEdit("en", key, Value: null));

        var draft = workspace.BuildDraftSnapshot();
        Assert.Contains("en", draft.Localization.Locales.Keys);
        Assert.Equal(0, draft.Localization.Locales["en"].Count);
        Assert.Equal(1, draft.Localization.Locales["pt-BR"].Count);
    }
}
