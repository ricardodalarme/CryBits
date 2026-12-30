using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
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
            WorkspaceTestData.LocalizationSet("en", ("en", key, "Text"))
        );
        var workspace = new ProjectSession(snapshot);

        workspace.Apply(new SetLocalizationEdit("en", key, Value: null));

        var draft = workspace.BuildDraftSnapshot();
        Assert.Empty(draft.Localization.SortedLocales);
        Assert.Empty(draft.Localization.Locales);
        Assert.False(draft.Localization.TryGet(key, out _));
    }

    /// <summary>A language stays until it is removed, even with no translation left.</summary>
    [Fact]
    public void Removing_the_last_entry_of_a_non_fallback_locale_keeps_the_language()
    {
        var key = new LocalizationKey("item.only");
        var snapshot = WorkspaceTestData.SnapshotWithLocalization(
            WorkspaceTestData.LocalizationSet("en", ("en", key, "Text"), ("pt-BR", key, "Texto"))
        );
        var workspace = new ProjectSession(snapshot);

        workspace.Apply(new SetLocalizationEdit("pt-BR", key, Value: null));

        var draft = workspace.BuildDraftSnapshot();
        Assert.Equal(["en", "pt-BR"], draft.Localization.SortedLocales);
        Assert.True(draft.Localization.ContainsInLocale(key, "en"));
    }

    /// <summary>A language is added empty, chosen as fallback and removed, one undo step each.</summary>
    [Fact]
    public void Languages_are_added_removed_and_chosen_as_fallback()
    {
        var key = new LocalizationKey("item.only");
        var workspace = new ProjectSession(
            WorkspaceTestData.SnapshotWithLocalization(WorkspaceTestData.LocalizationSet("en", ("en", key, "Text")))
        );

        workspace.Apply(new AddLocaleEdit("fr"));

        Assert.True(workspace.HasChanges);
        Assert.Equal(["en", "fr"], workspace.BuildDraftSnapshot().Localization.SortedLocales);
        workspace.Apply(new SetFallbackLocaleEdit("fr"));
        Assert.Equal("fr", workspace.BuildDraftSnapshot().Localization.FallbackLocale);
        Assert.Throws<ArgumentException>(() => workspace.Apply(new RemoveLocaleEdit("fr")));
        workspace.ApplyAll([new SetLocalizationEdit("en", key, null), new RemoveLocaleEdit("en")]);
        Assert.Equal(["fr"], workspace.BuildDraftSnapshot().Localization.SortedLocales);
        workspace.Undo();
        Assert.True(workspace.BuildDraftSnapshot().Localization.ContainsInLocale(key, "en"));
    }

    /// <summary>The fallback catalog stays present while another locale still has text.</summary>
    [Fact]
    public void Empty_fallback_catalog_is_kept_for_a_non_empty_set()
    {
        var key = new LocalizationKey("item.only");
        var snapshot = WorkspaceTestData.SnapshotWithLocalization(
            WorkspaceTestData.LocalizationSet("en", ("en", key, "Text"), ("pt-BR", key, "Texto"))
        );
        var workspace = new ProjectSession(snapshot);

        workspace.Apply(new SetLocalizationEdit("en", key, Value: null));

        var draft = workspace.BuildDraftSnapshot();
        Assert.Contains("en", draft.Localization.Locales.Keys);
        Assert.Equal(0, draft.Localization.Locales["en"].Count);
        Assert.Equal(1, draft.Localization.Locales["pt-BR"].Count);
    }
}
