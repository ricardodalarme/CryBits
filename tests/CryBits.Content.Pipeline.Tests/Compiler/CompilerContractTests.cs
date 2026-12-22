using CryBits.Content.Tests;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Identity and document-shape contract tests for the authoring workspace.</summary>
public sealed class CompilerContractTests
{
    /// <summary>Two manifest entries with one identity are a duplicate-id diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_duplicate_asset_id()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files =>
            {
                const string marker = "\n  ]\n}";
                var manifest = files.Authoring["assets.json"];
                var index = manifest.LastIndexOf(marker, StringComparison.Ordinal);
                files.Authoring["assets.json"] = string.Concat(
                    manifest.AsSpan(0, index),
                    $$"""
                    ,
                        {
                          "id": "{{CompilerTestWorkspace.IconAssetId}}",
                          "kind": "texture",
                          "path": "textures/sprite.png"
                        }
                    """,
                    marker);
            });

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.DuplicateId
                && diagnostic.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>Two UI documents with one identity are a duplicate-id diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_duplicate_ui_identity()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring["ui/second.json"] =
                $$"""
                {
                  "id": "{{CompilerTestWorkspace.UiDocumentId}}",
                  "screens": []
                }
                """);

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.DuplicateId
                && diagnostic.Source!.Contains("second.json", StringComparison.Ordinal));
    }

    /// <summary>One localization key defined twice is a duplicate-id diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_duplicate_localization_key()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring["localization/en-extra.json"] =
                """
                {
                  "locale": "en",
                  "entries": {
                    "class.warrior.name": "Duplicate"
                  }
                }
                """);

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.DuplicateId
                && diagnostic.Message.Contains("class.warrior.name", StringComparison.Ordinal));
    }

    /// <summary>One chunk coordinate authored twice is a duplicate-chunk diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_duplicate_chunk_coordinate()
    {
        using var workspace = CompilerTestWorkspace.Create(
            static files => files.Authoring[CompilerTestWorkspace.FirstMapPath] =
                files.Authoring[CompilerTestWorkspace.FirstMapPath].Replace(
                    "\"chunks\": [",
                    "\"chunks\": [ { \"x\": 0, \"y\": 0 },",
                    StringComparison.Ordinal));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            static diagnostic => diagnostic.Code == CompileDiagnosticCodes.DuplicateChunk);
    }
}
