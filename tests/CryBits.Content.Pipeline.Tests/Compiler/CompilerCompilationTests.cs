using CryBits.Content.Tests;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Bundles;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using System.Globalization;
using System.Text;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>
/// End-to-end compile tests: success, determinism, blocking rules, and structured failures.
/// </summary>
public sealed class CompilerCompilationTests
{
    /// <summary>The fixture compiles without any diagnostic.</summary>
    [Fact]
    public void Compile_accepts_the_fixture()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var result = workspace.Compile();

        Assert.True(result.Success, CompilerTestWorkspace.Describe(result));
        Assert.Empty(result.Diagnostics);
        Assert.NotEqual(ContentHash.Empty, result.BundleHash);
        Assert.NotEqual(ContentHash.Empty, result.SchemaHash);
    }

    /// <summary>Two compiles of the same input are byte-identical.</summary>
    [Fact]
    public void Compile_is_byte_deterministic()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var first = workspace.CompileToBytes();
        var second = workspace.CompileToBytes();

        Assert.Equal(first.Bytes, second.Bytes);
        Assert.Equal(first.Result.BundleHash, second.Result.BundleHash);
        Assert.Equal(ContentHash.From(first.Bytes), first.Result.BundleHash);
    }

    /// <summary>Compilation does not depend on the ambient culture.</summary>
    [Fact]
    public void Compile_is_culture_invariant()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var first = workspace.CompileToBytes().Bytes;

        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            CultureInfo.CurrentUICulture = new CultureInfo("tr-TR");
            var second = workspace.CompileToBytes().Bytes;
            Assert.Equal(first, second);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    /// <summary>The bundle carries all seven sections and round-trips through the reader.</summary>
    [Fact]
    public void Compile_emits_every_bundle_section()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();

        var read = ContentBundleReader.Read(bytes, result.SchemaHash);

        Assert.True(read.Success, read.Error?.Message);
        Assert.Equal(CompilerTestWorkspace.Revision, read.Bundle!.Revision);
        Assert.Equal(result.BundleHash, ContentHash.From(bytes));

        var ids = read.Bundle.Sections.Select(static section => section.Id).ToArray();
        Assert.Equal(
            [
                ContentSectionId.Assets,
                ContentSectionId.Definitions,
                ContentSectionId.Maps,
                ContentSectionId.Rules,
                ContentSectionId.Localization,
                ContentSectionId.UiDocuments,
                ContentSectionId.Metadata,
            ],
            ids);
        Assert.All(read.Bundle.Sections, static section => Assert.True(section.Payload.Length > 0));
    }

    /// <summary>The bundle never embeds an absolute path, a source path, or a timestamp.</summary>
    [Fact]
    public void Compile_does_not_embed_paths_or_timestamps()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var (bytes, result) = workspace.CompileToBytes();
        var read = ContentBundleReader.Read(bytes, result.SchemaHash);
        Assert.True(read.Success, read.Error?.Message);

        var text = string.Concat(
            read.Bundle!.Sections.Select(static section => Encoding.UTF8.GetString(section.Payload.Span)));

        Assert.DoesNotContain(workspace.Root, text, StringComparison.Ordinal);
        Assert.DoesNotContain("definitions/core.json", text, StringComparison.Ordinal);
        Assert.DoesNotContain("textures/sprite.png", text, StringComparison.Ordinal);
        Assert.DoesNotContain("fonts/ui.ttf", text, StringComparison.Ordinal);
        Assert.DoesNotContain("audio/hit.wav", text, StringComparison.Ordinal);
        Assert.DoesNotContain("T00:00", text, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-", text, StringComparison.Ordinal);
        Assert.Contains("crybits-content-compiler", text, StringComparison.Ordinal);
    }

    /// <summary>A validation error blocks emission and creates no output file.</summary>
    [Fact]
    public void Compile_blocks_on_a_validation_error()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring[CompilerTestWorkspace.DefinitionsPath] =
                files.Authoring[CompilerTestWorkspace.DefinitionsPath]
                    .Replace("\"maxStack\": 99", "\"maxStack\": 0", StringComparison.Ordinal));
        var output = Path.Combine(workspace.Root, "blocked.cbz");

        var result = workspace.Compile(strict: true, outputPath: output);

        Assert.False(result.Success);
        Assert.Equal(ContentHash.Empty, result.BundleHash);
        Assert.False(File.Exists(output));
        Assert.Null(result.BundlePath);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == "content.gameplay.invalid-max-stack"
                && diagnostic.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>A warning is allowed when strict mode is off and blocks when it is on.</summary>
    [Fact]
    public void Compile_treats_warnings_by_strict_mode()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring[CompilerTestWorkspace.LocalizationPath] =
                files.Authoring[CompilerTestWorkspace.LocalizationPath]
                    .Replace("\"A sturdy fighter.\"", "\"\"", StringComparison.Ordinal));

        var nonStrict = workspace.Compile(strict: false);
        Assert.True(nonStrict.Success, CompilerTestWorkspace.Describe(nonStrict));
        Assert.Contains(
            nonStrict.Diagnostics,
            static diagnostic => diagnostic.Code == "content.localization.empty-translation"
                && diagnostic.Severity == DiagnosticSeverity.Warning);

        var strict = workspace.Compile(strict: true);
        Assert.False(strict.Success);
        Assert.Contains(
            strict.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.StrictWarning);
    }

    /// <summary>Malformed JSON is a structured diagnostic and does not throw.</summary>
    [Fact]
    public void Compile_reports_malformed_json()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring["maps/broken.json"] = "{ \"id\": ");

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.MalformedJson
                && diagnostic.Source!.Contains("broken.json", StringComparison.Ordinal));
    }

    /// <summary>A duplicate identity is a structured diagnostic and does not throw.</summary>
    [Fact]
    public void Compile_reports_duplicate_ids()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring["definitions/duplicate.json"] = DuplicateClass());

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.DuplicateId
                && diagnostic.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>A manifest entry with no file is a structured diagnostic.</summary>
    [Fact]
    public void Compile_reports_missing_asset_files()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Assets.Remove("textures/icon.png"));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.MissingAssetFile);
    }

    /// <summary>A definition that references an unknown asset is reported by validation.</summary>
    [Fact]
    public void Compile_reports_missing_asset_references()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring[CompilerTestWorkspace.DefinitionsPath] =
                files.Authoring[CompilerTestWorkspace.DefinitionsPath]
                    .Replace(
                        CompilerTestWorkspace.IconAssetId.ToString("D"),
                        "66666666-0000-0000-0000-00000000ffff",
                        StringComparison.Ordinal));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == "content.reference.missing-asset");
    }

    /// <summary>The compiler only references the content layers and the rasterization packages.</summary>
    [Fact]
    public void Compiler_assembly_has_no_runtime_editor_or_server_references()
    {
        var forbidden = new[]
        {
            "CryBits.Simulation",
            "CryBits.Contracts",
            "CryBits.Contracts.Movement",
            "CryBits.Protocol",
            "CryBits.Net",
            "CryBits.Persistence",
            "CryBits.Editor",
            "CryBits.Client",
            "CryBits.Server",
            "CryBits.Rendering",
        };

        var references = typeof(ContentCompiler).Assembly
            .GetReferencedAssemblies()
            .Select(static assembly => assembly.Name ?? string.Empty)
            .ToArray();

        foreach (var name in forbidden)
        {
            Assert.DoesNotContain(name, references);
        }
    }

    private static string DuplicateClass() =>
        $$"""
        {
          "classes": [
            {
              "id": "{{CompilerTestWorkspace.ClassId}}",
              "name": "class.warrior.name",
              "description": "class.warrior.description",
              "sprite": "{{CompilerTestWorkspace.SpriteAssetId}}",
              "allowedGenders": "unisex",
              "baseStats": {
                "strength": 5,
                "endurance": 4,
                "intelligence": 3,
                "agility": 2,
                "will": 1
              },
              "baseVitals": { "hp": 100, "mp": 50, "maxHp": 100, "maxMp": 50 },
              "startingItems": [],
              "startMap": "{{CompilerTestWorkspace.FirstMapId}}",
              "startPosition": { "x": 10, "y": 10 },
              "startDirection": "down"
            }
          ]
        }
        """;
}
