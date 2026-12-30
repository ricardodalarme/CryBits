using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Rules;
using CryBits.Core.Diagnostics;
using CryBits.Editor.Panels.Localization;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Tests;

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
        Assert.Equal(["{0}", "{name}"], LocalizationPlaceholders.Extract("Hello {name}, score {0} and {{literal}}."));
        Assert.True(
            LocalizationPlaceholders.Mismatch("Hello {name} {0}", "Ola {name}", out var missing, out var extra)
        );
        Assert.Equal(["{0}"], missing);
        Assert.Empty(extra);
        Assert.False(LocalizationPlaceholders.Mismatch("Hello {name} {0}", "Ola {name} {0}", out _, out _));
    }

    [Fact]
    public void LocalizationValidation_FlagsMissingKeysAndPlaceholders()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);

        var missingTranslation = Assert.Single(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == LocalizationDiagnosticCodes.MissingTranslation
        );
        Assert.Equal(DiagnosticSeverity.Warning, missingTranslation.Severity);
        Assert.Equal("localization/pt-BR/score", missingTranslation.Source);
        Assert.DoesNotContain(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch
        );

        module.SelectedLocale = "pt-BR";
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));
        module.Entry.Value = "Ola";
        module.SaveEntry();

        var mismatch = Assert.Single(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch
        );
        Assert.Equal(DiagnosticSeverity.Error, mismatch.Severity);
        Assert.Contains("missing {name}", mismatch.Message, StringComparison.Ordinal);
        Assert.Equal("localization/pt-BR/greeting", mismatch.Source);
        Assert.True(session.HasChanges);
        Assert.Equal("Ola", module.Entry.Value);

        session.Undo();
        Assert.Equal("Ola {name}", module.Entry.Value);
        Assert.DoesNotContain(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch
        );

        session.Redo();
        Assert.Equal("Ola", module.Entry.Value);
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == LocalizationDiagnosticCodes.PlaceholderMismatch
        );
    }

    [Fact]
    public void FallbackPreview_ResolvesFallbackAndReportsMissingKeys()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);

        module.SelectedLocale = "pt-BR";
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Score));

        Assert.False(module.SelectedEntry!.HasValue);
        Assert.True(module.SelectedEntry.HasFallback);
        Assert.True(module.Entry.PreviewUsesFallback);
        Assert.False(module.Entry.PreviewMissing);
        Assert.Equal("en", module.Entry.PreviewSource);
        Assert.Equal("Score: {0}", module.Entry.PreviewText);

        module.Entry.Value = "Pontos: {0}";
        module.SaveEntry();

        Assert.Equal("Pontos: {0}", module.Entry.PreviewText);
        Assert.Equal("pt-BR", module.Entry.PreviewSource);
        Assert.False(module.Entry.PreviewUsesFallback);

        module.NewEntry.Key = "only.pt";
        module.NewEntry.Value = "Somente";
        module.AddEntry();

        var missingFallback = Assert.Single(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == LocalizationDiagnosticCodes.MissingFallbackKey
        );
        Assert.Equal(DiagnosticSeverity.Error, missingFallback.Severity);
        Assert.Equal("localization/en/only.pt", missingFallback.Source);

        module.SelectedLocale = "en";
        module.SelectedEntry = module.Entries.Single(row => row.KeyText == "only.pt");
        Assert.True(module.Entry.PreviewMissing);
        Assert.Equal("only.pt", module.Entry.PreviewText);
    }

    [Fact]
    public async Task LocalizationDiagnostics_NavigateToTheLocaleAndKey()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var shell = new ShellViewModel(new FakeEditorDialogs(), EditorTestData.Options());
        await shell.ShowAsync(
            new ProjectSession(gateway.BaseSnapshot, gateway),
            "test",
            TestContext.Current.CancellationToken
        );

        var item = Assert.Single(shell.Checking.Diagnostics, diagnostic =>
            diagnostic.Code == LocalizationDiagnosticCodes.MissingTranslation
        );
        Assert.Equal(DocumentPath.Localization("pt-BR", Score), item.Target);

        shell.Checking.SelectedDiagnostic = item;
        shell.Checking.Navigate(shell.Checking.SelectedDiagnostic!);

        Assert.Equal("localization", shell.SelectedModule?.Id);
        var module = Assert.IsType<LocalizationEditorViewModel>(
            shell.Modules.Single(static candidate => candidate.Id == "localization")
        );
        Assert.Equal("pt-BR", module.SelectedLocale);
        Assert.Equal("score", module.SelectedEntry?.KeyText);
        Assert.Contains("localization/pt-BR/score", shell.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_IncludesEveryLocaleTheAuthorEdited()
    {
        var gateway = new FakeContentStore { BaseSnapshot = EditorTestData.EmptyBase() };
        using var shell = new ShellViewModel(new FakeEditorDialogs(), EditorTestData.Options());
        var session = new ProjectSession(gateway.BaseSnapshot, gateway);
        await shell.ShowAsync(session, "test", TestContext.Current.CancellationToken);

        var localization = Assert.IsType<LocalizationEditorViewModel>(
            shell.Modules.Single(static module => module.Id == "localization")
        );
        localization.NewEntry.Key = "menu.play";
        localization.NewEntry.Value = "Play";
        localization.AddEntry();
        localization.Locales.NewCode = "pt-BR";
        localization.Locales.Add();
        localization.NewEntry.Key = "menu.play";
        localization.NewEntry.Value = "Jogar";
        localization.AddEntry();

        Assert.True(shell.Checking.IsDirty);
        Assert.Contains(session.Diff().Changes, change =>
            string.Equals(
                change.Path.ToString(),
                DocumentPath.Localization("pt-BR", new LocalizationKey("menu.play")).ToString(),
                StringComparison.Ordinal
            )
        );

        var edits = session.Edits;
        await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Single(gateway.Saved);

        SetLocalizationEdit[] localizationEdits = [.. edits.OfType<SetLocalizationEdit>()];
        Assert.Contains(localizationEdits, edit =>
            edit.Locale == "en" && edit.Key.Value == "menu.play" && edit.Value == "Play"
        );
        Assert.Contains(localizationEdits, edit =>
            edit.Locale == "pt-BR" && edit.Key.Value == "menu.play" && edit.Value == "Jogar"
        );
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
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        string[] before = [.. module.Locales.Codes];

        module.Locales.NewCode = code;
        module.Locales.Add();

        Assert.Equal(before, module.Locales.Codes);
        Assert.Equal("en", module.SelectedLocale);
    }

    [Fact]
    public void AddLocale_CanonicalizesAndNeverCreatesASecondSpelling()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);

        module.Locales.NewCode = "PT-br";
        module.Locales.Add();
        Assert.Equal("pt-BR", module.SelectedLocale);

        module.Locales.NewCode = "zh-hant-tw";
        module.Locales.Add();
        Assert.Equal("zh-Hant-TW", module.SelectedLocale);
        Assert.Equal(["en", "pt-BR", "zh-Hant-TW"], module.Locales.Codes);
    }

    [Fact]
    public void RemovingTheLastDefinitionOfAKey_RemovesItsRow()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.NewEntry.Key = "temporary";
        module.NewEntry.Value = "Soon gone";
        module.AddEntry();
        module.SelectedEntry = module.Entries.Single(row => row.KeyText == "temporary");

        module.RemoveEntry();

        Assert.DoesNotContain(module.Entries, row => row.KeyText == "temporary");
        Assert.NotNull(module.SelectedEntry);
    }

    [Fact]
    public void SavingAnEmptyBoxOnAnUntranslatedRow_KeepsTheFallback()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.SelectedLocale = "pt-BR";
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Score));

        module.SaveEntry();

        Assert.False(session.HasChanges);
        Assert.True(module.Entry.PreviewUsesFallback);
        Assert.Equal("Score: {0}", module.Entry.PreviewText);
    }

    [Fact]
    public void AddingAKeyTheLocaleAlreadyHas_DoesNotOverwriteIt()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.NewEntry.Key = "greeting";
        module.NewEntry.Value = "Overwritten";

        module.AddEntry();

        Assert.False(session.HasChanges);
        Assert.Equal("Overwritten", module.NewEntry.Value);
        Assert.Equal("Hello {name}", module.Entries.Single(row => row.Key.Equals(Greeting)).Value);
    }

    [Fact]
    public void UnsavedText_SurvivesSelectionAndUnrelatedSessionChanges()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));
        module.Entry.Value = "Half typed";

        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Score));
        Assert.Equal("Score: {0}", module.Entry.Value);
        module.SelectedLocale = "pt-BR";
        module.SelectedLocale = "en";
        module.NewEntry.Key = "unrelated";
        module.NewEntry.Value = "Unrelated";
        module.AddEntry();
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));

        Assert.Equal("Half typed", module.Entry.Value);
    }

    [Fact]
    public void UnsavedText_IsReplacedWhenTheStoredValueChanges()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MultiLocaleBase() };
        using var session = new ProjectSession(MultiLocaleBase(), gateway);
        using var module = new LocalizationEditorViewModel();
        module.AttachSession(session);
        module.SelectedEntry = module.Entries.Single(row => row.Key.Equals(Greeting));
        module.Entry.Value = "Saved";
        module.SaveEntry();
        module.Entry.Value = "Half typed";

        session.Undo();

        Assert.Equal("Hello {name}", module.Entry.Value);
    }

    [Fact]
    public Task UsedBy_OpensTheDocumentThatShowsTheKey() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var game = StarterGameCopy.Create();
            try
            {
                using var shell = new ShellViewModel(new FakeEditorDialogs(), EditorTestData.Options());
                await shell.Projects.OpenProjectAsync(game, TestContext.Current.CancellationToken);
                var module = shell.Modules.OfType<LocalizationEditorViewModel>().Single();
                shell.SelectedModule = module;
                module.SelectedEntry = module.Entries.First(entry =>
                {
                    module.SelectedEntry = entry;
                    return module.Entry.Rows.Count > 0;
                });

                module.Entry.Rows[0].Open.Execute(null);

                Assert.NotSame(module, shell.SelectedModule);
            }
            finally
            {
                Directory.Delete(game, recursive: true);
            }
        });

    private static ContentSnapshot MultiLocaleBase()
    {
        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>
                .Empty.Add(
                    "en",
                    new LocalizationCatalog(
                        "en",
                        ImmutableDictionary<LocalizationKey, string>
                            .Empty.Add(Greeting, "Hello {name}")
                            .Add(Score, "Score: {0}")
                    )
                )
                .Add(
                    "pt-BR",
                    new LocalizationCatalog(
                        "pt-BR",
                        ImmutableDictionary<LocalizationKey, string>.Empty.Add(Greeting, "Ola {name}")
                    )
                ),
            "en"
        );

        return new ContentSnapshot(
            EditorTestData.BaseRevision,
            ContentSchemaVersion.Current,
            DefinitionSet.Empty,
            MapCatalog.Empty,
            AssetCatalog.Empty,
            GameRules.Default,
            localization
        );
    }
}
