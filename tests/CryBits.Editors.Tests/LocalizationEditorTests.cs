using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Editors.Modules.Localization;
using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using System.Collections.Immutable;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The Localization module: per-locale tables, typed edits, missing-key/placeholder validation,
/// fallback preview, navigation, undo/redo, and publish replay.
/// </summary>
public sealed class LocalizationEditorTests
{
    private static readonly LocalizationKey Greeting = new("greeting");
    private static readonly LocalizationKey Score = new("score");

    [Fact]
    public void Placeholders_ExtractAndCompareArguments()
    {
        Assert.Equal(
            ["{0}", "{name}"],
            LocalizationPlaceholders.Extract("Hello {name}, score {0} and {{literal}}."));
        Assert.True(LocalizationPlaceholders.Mismatch("Hello {name} {0}", "Ola {name}", out var missing, out var extra));
        Assert.Equal(["{0}"], missing);
        Assert.Empty(extra);
        Assert.False(LocalizationPlaceholders.Mismatch("Hello {name} {0}", "Ola {name} {0}", out _, out _));
    }

    [Fact]
    public void LocalizationValidation_FlagsMissingKeysAndPlaceholders()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);

        var missingTranslation = Assert.Single(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == LocalizationDiagnosticCodes.MissingTranslation);
        Assert.Equal(DiagnosticSeverity.Warning, missingTranslation.Severity);
        Assert.Equal("localization/pt-BR/score", missingTranslation.Source);
        Assert.DoesNotContain(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch);

        module.SelectedLocale = "pt-BR";
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));
        module.EntryValue = "Ola";
        module.SaveEntry();

        var mismatch = Assert.Single(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch);
        Assert.Equal(DiagnosticSeverity.Error, mismatch.Severity);
        Assert.Contains("missing {name}", mismatch.Message, StringComparison.Ordinal);
        Assert.Equal("localization/pt-BR/greeting", mismatch.Source);
        Assert.True(session.HasChanges);
        Assert.Equal("Ola", module.EntryValue);

        session.Undo();
        Assert.Equal("Ola {name}", module.EntryValue);
        Assert.DoesNotContain(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch);

        session.Redo();
        Assert.Equal("Ola", module.EntryValue);
        Assert.Contains(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch);
    }

    [Fact]
    public void FallbackPreview_ResolvesFallbackAndReportsMissingKeys()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);

        module.SelectedLocale = "pt-BR";
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Score));

        Assert.False(module.SelectedEntry!.HasValue);
        Assert.True(module.SelectedEntry.HasFallback);
        Assert.True(module.PreviewUsesFallback);
        Assert.False(module.PreviewMissing);
        Assert.Equal("en", module.PreviewSource);
        Assert.Equal("Score: {0}", module.PreviewText);

        module.EntryValue = "Pontos: {0}";
        module.SaveEntry();

        Assert.Equal("Pontos: {0}", module.PreviewText);
        Assert.Equal("pt-BR", module.PreviewSource);
        Assert.False(module.PreviewUsesFallback);

        module.NewKey = "only.pt";
        module.NewValue = "Somente";
        module.AddEntry();

        var missingFallback = Assert.Single(
            module.EditorDiagnostics,
            diagnostic => diagnostic.Code == LocalizationDiagnosticCodes.MissingFallbackKey);
        Assert.Equal(DiagnosticSeverity.Error, missingFallback.Severity);
        Assert.Equal("localization/en/only.pt", missingFallback.Source);

        module.SelectedLocale = "en";
        module.PreviewKey = "only.pt";
        Assert.True(module.PreviewMissing);
        Assert.Equal("only.pt", module.PreviewText);
    }

    [Fact]
    public async Task LocalizationDiagnostics_NavigateToTheLocaleAndKey()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        var payloads = new EditorAssetPayloadStore();
        using var shell = new ShellViewModel(
            new FakeEditorSessionFactory(gateway, payloads),
            new FakeEditorDialogs(),
            EditorTestData.Options(),
            payloads);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        var item = Assert.Single(
            shell.Diagnostics,
            diagnostic => diagnostic.Code == LocalizationDiagnosticCodes.MissingTranslation);
        Assert.Equal(DocumentPath.Localization("pt-BR", Score), item.Target);

        shell.SelectedDiagnostic = item;
        shell.NavigateDiagnosticCommand.Execute(null);

        Assert.Equal("localization", shell.SelectedModule?.Id);
        var module = Assert.IsType<LocalizationEditorViewModel>(
            shell.Modules.Single(static candidate => candidate.Id == "localization"));
        Assert.Equal("pt-BR", module.SelectedLocale);
        Assert.Equal("score", module.SelectedEntry?.KeyText);
        Assert.Contains("localization/pt-BR/score", shell.NavigationTarget, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishReplay_IncludesEveryLocaleTheAuthorEdited()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = EditorTestData.EmptyBase() };
        var payloads = new EditorAssetPayloadStore();
        using var shell = new ShellViewModel(
            new FakeEditorSessionFactory(gateway, payloads),
            new FakeEditorDialogs(),
            EditorTestData.Options(),
            payloads);
        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        var localization = Assert.IsType<LocalizationEditorViewModel>(
            shell.Modules.Single(static module => module.Id == "localization"));
        localization.NewKey = "menu.play";
        localization.NewValue = "Play";
        localization.AddEntry();
        localization.NewLocaleCode = "pt-BR";
        localization.AddLocale();
        localization.NewKey = "menu.play";
        localization.NewValue = "Jogar";
        localization.AddEntry();

        Assert.True(shell.IsDirty);
        Assert.Contains(
            shell.DiffChanges,
            change => string.Equals(
                change.Path,
                DocumentPath.Localization("pt-BR", new LocalizationKey("menu.play")).ToString(),
                StringComparison.Ordinal));

        await shell.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Single(gateway.Published);
        Assert.Contains("Published validated revision", shell.StatusMessage, StringComparison.OrdinalIgnoreCase);

        SetLocalizationEdit[] localizationEdits = [.. gateway.LastEdits.OfType<SetLocalizationEdit>()];
        Assert.Contains(
            localizationEdits,
            edit => edit.Locale == "en" && edit.Key.Value == "menu.play" && edit.Value == "Play");
        Assert.Contains(
            localizationEdits,
            edit => edit.Locale == "pt-BR" && edit.Key.Value == "menu.play" && edit.Value == "Jogar");
    }

    [Theory]
    [InlineData("pt_BR")]
    [InlineData("pt.BR")]
    [InlineData("pt BR")]
    [InlineData("../en")]
    [InlineData("nul")]
    [InlineData("")]
    public void AddLocale_RejectsUnsafeCodes(string code)
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        string[] before = [.. module.Locales];

        module.NewLocaleCode = code;
        module.AddLocale();

        Assert.Equal(before, module.Locales);
        Assert.Equal("en", module.SelectedLocale);
    }

    [Fact]
    public void AddLocale_CanonicalizesAndNeverCreatesASecondSpelling()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);

        module.NewLocaleCode = "PT-br";
        module.AddLocale();
        Assert.Equal("pt-BR", module.SelectedLocale);

        module.NewLocaleCode = "zh-hant-tw";
        module.AddLocale();
        Assert.Equal("zh-Hant-TW", module.SelectedLocale);
        Assert.Equal(["en", "pt-BR", "zh-Hant-TW"], module.Locales);
    }

    [Fact]
    public void RemovingTheLastDefinitionOfAKey_RemovesItsRow()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.NewKey = "temporary";
        module.NewValue = "Soon gone";
        module.AddEntry();
        module.SelectedEntry = module.Entries.Single(row => row.KeyText == "temporary");

        module.RemoveEntry();

        Assert.DoesNotContain(module.Entries, row => row.KeyText == "temporary");
        Assert.NotNull(module.SelectedEntry);
    }

    [Fact]
    public void SavingAnEmptyBoxOnAnUntranslatedRow_KeepsTheFallback()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.SelectedLocale = "pt-BR";
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Score));

        module.SaveEntry();

        Assert.False(session.HasChanges);
        Assert.True(module.PreviewUsesFallback);
        Assert.Equal("Score: {0}", module.PreviewText);
    }

    [Fact]
    public void AddingAKeyTheLocaleAlreadyHas_DoesNotOverwriteIt()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.NewKey = "greeting";
        module.NewValue = "Overwritten";

        module.AddEntry();

        Assert.False(session.HasChanges);
        Assert.Equal("Overwritten", module.NewValue);
        Assert.Equal("Hello {name}", module.Entries.Single(row => row.Key.Equals(Greeting)).Value);
    }

    [Fact]
    public void UnsavedText_SurvivesSelectionAndUnrelatedSessionChanges()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));
        module.EntryValue = "Half typed";

        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Score));
        Assert.Equal("Score: {0}", module.EntryValue);
        module.SelectedLocale = "pt-BR";
        module.SelectedLocale = "en";
        module.NewKey = "unrelated";
        module.NewValue = "Unrelated";
        module.AddEntry();
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));

        Assert.Equal("Half typed", module.EntryValue);
    }

    [Fact]
    public void UnsavedText_IsReplacedWhenTheStoredValueChanges()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MultiLocaleBase() };
        using var session = new EditorWorkspaceSession(MultiLocaleBase(), gateway, "test-editor");
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));
        module.EntryValue = "Saved";
        module.SaveEntry();
        module.EntryValue = "Half typed";

        session.Undo();

        Assert.Equal("Hello {name}", module.EntryValue);
    }

    private static ContentSnapshot MultiLocaleBase()
    {
        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty
                .Add(
                    "en",
                    new LocalizationCatalog(
                        "en",
                        ImmutableDictionary<LocalizationKey, string>.Empty
                            .Add(Greeting, "Hello {name}")
                            .Add(Score, "Score: {0}")))
                .Add(
                    "pt-BR",
                    new LocalizationCatalog(
                        "pt-BR",
                        ImmutableDictionary<LocalizationKey, string>.Empty
                            .Add(Greeting, "Ola {name}"))),
            "en");

        return new ContentSnapshot(
            EditorTestData.BaseRevision,
            ContentSchemaVersion.Current,
            DefinitionSet.Empty,
            MapCatalog.Empty,
            AssetCatalog.Empty,
            GameRules.Default,
            localization);
    }
}
