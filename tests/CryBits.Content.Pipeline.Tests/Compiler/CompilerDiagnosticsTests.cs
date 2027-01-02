using System.Text;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>
/// Failure-path tests: every invalid input becomes a structured diagnostic instead of an exception,
/// and diagnostics never leak a host path.
/// </summary>
public sealed class CompilerDiagnosticsTests
{
    /// <summary>A null list entry is reported with the field that holds it.</summary>
    [Fact]
    public void Compile_names_the_field_of_a_null_list_entry()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["definitions/broken.json"] =
                /*lang=json,strict*/
                """{ "shops": [ { "id": "44444444-0000-0000-0000-0000000000ff", "name": "shop.broken.name", "items": [ null ] } ] }"""
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static d => d.Message.Contains("'items[0]'", StringComparison.Ordinal));
    }

    /// <summary>An empty name is refused for every definition that needs one.</summary>
    [Fact]
    public void Compile_reports_an_empty_name()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["definitions/broken.json"] =
                /*lang=json,strict*/
                """{ "rarities": [ { "id": "44444444-0000-0000-0000-0000000000fe", "name": "", "key": "common" } ] }"""
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static d =>
            d.Message.Contains("rarity definition must reference a non-empty name", StringComparison.Ordinal)
        );
    }

    /// <summary>A negative sprite pivot is an invalid-value diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_negative_pivot()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["assets.json"] = files
                .Authoring["assets.json"]
                .Replace("\"pivotX\": 16", "\"pivotX\": -16", StringComparison.Ordinal)
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, IsInvalidValue);
    }

    /// <summary>A frame with a zero duration is an invalid-value diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_zero_duration_frame()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["assets.json"] = ReplaceFirst(
                files.Authoring["assets.json"],
                /*lang=json,strict*/
                "{ \"x\": 0, \"y\": 0, \"width\": 32, \"height\": 32, \"durationTicks\": 4 }",
                /*lang=json,strict*/
                "{ \"x\": 0, \"y\": 0, \"width\": 32, \"height\": 32, \"durationTicks\": 0 }"
            )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, IsInvalidValue);
    }

    /// <summary>A frame with a zero size is an invalid-value diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_zero_size_frame()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["assets.json"] = ReplaceFirst(
                files.Authoring["assets.json"],
                /*lang=json,strict*/
                "{ \"x\": 0, \"y\": 0, \"width\": 32, \"height\": 32, \"durationTicks\": 4 }",
                /*lang=json,strict*/
                "{ \"x\": 0, \"y\": 0, \"width\": 0, \"height\": 32, \"durationTicks\": 4 }"
            )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, IsInvalidValue);
    }

    /// <summary>A frame with a negative origin is an invalid-value diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_negative_frame_origin()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["assets.json"] = ReplaceFirst(
                files.Authoring["assets.json"],
                /*lang=json,strict*/
                "{ \"x\": 0, \"y\": 0, \"width\": 32, \"height\": 32, \"durationTicks\": 4 }",
                /*lang=json,strict*/
                "{ \"x\": -1, \"y\": 0, \"width\": 32, \"height\": 32, \"durationTicks\": 4 }"
            )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, IsInvalidValue);
    }

    /// <summary>A frame that extends beyond the source sheet is an invalid-value diagnostic.</summary>
    [Fact]
    public void Compile_reports_a_frame_outside_the_sheet()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["assets.json"] = ReplaceFirst(
                files.Authoring["assets.json"],
                /*lang=json,strict*/
                "{ \"x\": 32, \"y\": 0, \"width\": 32, \"height\": 32, \"durationTicks\": 6 }",
                /*lang=json,strict*/
                "{ \"x\": 48, \"y\": 0, \"width\": 32, \"height\": 32, \"durationTicks\": 6 }"
            )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, IsInvalidValue);
    }

    /// <summary>A float WAV with a non-32-bit sample declaration is rejected without throwing.</summary>
    /// <param name="bitsPerSample">The declared sample width.</param>
    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    public void Compile_rejects_float_wav_with_the_wrong_sample_width(int bitsPerSample)
    {
        using var workspace = CompilerTestWorkspace.Create(static files => { });
        workspace.Files.Assets["audio/hit.wav"] = WorkspaceFiles.FloatWav(22050, 1, 8, bitsPerSample);

        // The fixture is written at construction time; replace the file in place.
        File.WriteAllBytes(
            Path.Combine(workspace.AssetRoot, "audio", "hit.wav"),
            workspace.Files.Assets["audio/hit.wav"]
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.AudioInvalid && diagnostic.Severity == DiagnosticSeverity.Error
        );
    }

    /// <summary>A zero-frame WAV at a non-canonical rate is a diagnostic, not an index exception.</summary>
    [Fact]
    public void Compile_reports_a_zero_length_wav_at_a_noncanonical_rate()
    {
        using var workspace = CompilerTestWorkspace.Create(static files => { });
        var empty = WorkspaceFiles.Wav(22050, 1, 0);
        File.WriteAllBytes(Path.Combine(workspace.AssetRoot, "audio", "hit.wav"), empty);

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.AudioInvalid
        );
    }

    /// <summary>An empty revision is an invalid-request diagnostic.</summary>
    [Fact]
    public void Compile_rejects_the_empty_revision()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                ContentRevision.Empty,
                CompilerTestWorkspace.SchemaVersion
            )
        );

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidRequest
        );
    }

    /// <summary>A schema version this compiler does not implement is an invalid-request diagnostic.</summary>
    /// <param name="value">The requested schema version.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(15)]
    public void Compile_rejects_an_unimplemented_schema_version(int value)
    {
        using var workspace = CompilerTestWorkspace.Create();

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                CompilerTestWorkspace.Revision,
                new ContentSchemaVersion(value)
            )
        );

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidRequest
        );
    }

    /// <summary>Missing roots are invalid-request diagnostics.</summary>
    [Fact]
    public void Compile_rejects_missing_roots()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                string.Empty,
                string.Empty,
                CompilerTestWorkspace.Revision,
                CompilerTestWorkspace.SchemaVersion
            )
        );

        Assert.False(result.Success);
        Assert.Equal(
            2,
            result.Diagnostics.Count(static diagnostic => diagnostic.Code == CompileDiagnosticCodes.InvalidRequest)
        );
    }

    /// <summary>A missing authoring root diagnostic names a fixed label, never a host path.</summary>
    [Fact]
    public void Compile_reports_a_missing_root_without_a_host_path()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var missing = Path.Combine(workspace.Root, "does-not-exist");

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                missing,
                workspace.AssetRoot,
                CompilerTestWorkspace.Revision,
                CompilerTestWorkspace.SchemaVersion
            )
        );

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic => diagnostic.Code == CompileDiagnosticCodes.MissingRoot);
        AssertDiagnosticsContainNoAbsolutePath(result, workspace.Root, missing);
    }

    /// <summary>Malformed JSON in any authoring document is a malformed-json diagnostic.</summary>
    /// <param name="path">The document to break.</param>
    [Theory]
    [InlineData("rules.json")]
    [InlineData("assets.json")]
    [InlineData("ui/hud.json")]
    public void Compile_reports_malformed_json(string path)
    {
        using var workspace = CompilerTestWorkspace.Create(files => files.Authoring[path] = "{ \"unterminated\": ");

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.MalformedJson
        );
    }

    /// <summary>An out-of-range numeric value is a schema error, not a JSON syntax error.</summary>
    [Fact]
    public void Compile_distinguishes_an_out_of_range_value_from_malformed_json()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring[CompilerTestWorkspace.FirstMapPath] = ReplaceFirst(
                files.Authoring[CompilerTestWorkspace.FirstMapPath],
                "\"assetIndex\": [1,",
                "\"assetIndex\": [70000,"
            )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidDocument
        );
        Assert.DoesNotContain(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.MalformedJson
        );
    }

    /// <summary>A layer id has one spelling, so two keys cannot name the same layer.</summary>
    [Fact]
    public void Compile_rejects_a_layer_key_that_is_not_canonical()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring[CompilerTestWorkspace.FirstMapPath] = ReplaceFirst(
                files.Authoring[CompilerTestWorkspace.FirstMapPath],
                "\"1\": {",
                "\"01\": {"
            )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidChunk
        );
    }

    /// <summary>A wrongly typed value is a schema error, not a JSON syntax error.</summary>
    [Fact]
    public void Compile_distinguishes_a_wrong_type_from_malformed_json()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = ReplaceFirst(
                files.Authoring[CompilerTestWorkspace.DefinitionsPath],
                "\"startPosition\": { \"x\": 10",
                "\"startPosition\": { \"x\": \"5\""
            )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.InvalidDocument
        );
        Assert.DoesNotContain(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.MalformedJson
        );
    }

    /// <summary>An absolute asset path is rejected before any file is opened.</summary>
    [Fact]
    public void Compile_rejects_an_absolute_asset_path()
    {
        using var workspace = CompilerTestWorkspace.Create(static files => { });
        var absolute = (workspace.AssetRoot + "/textures/sprite.png").Replace('\\', '/');

        workspace.Files.Authoring["assets.json"] = workspace
            .Files.Authoring["assets.json"]
            .Replace("\"path\": \"textures/sprite.png\"", $"\"path\": \"{absolute}\"", StringComparison.Ordinal);
        File.WriteAllText(
            Path.Combine(workspace.AuthoringRoot, "assets.json"),
            workspace.Files.Authoring["assets.json"],
            new UTF8Encoding(false)
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, IsInvalidValue);
    }

    /// <summary>A parent-directory escape is rejected before any file is opened.</summary>
    [Fact]
    public void Compile_rejects_a_parent_directory_escape()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring["assets.json"] = files
                .Authoring["assets.json"]
                .Replace(
                    "\"path\": \"textures/sprite.png\"",
                    "\"path\": \"../../escape.png\"",
                    StringComparison.Ordinal
                )
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, IsInvalidValue);
    }

    /// <summary>An OGG asset without the container magic is rejected instead of passed through.</summary>
    [Fact]
    public void Compile_rejects_a_non_ogg_payload_with_an_ogg_extension()
    {
        using var workspace = CompilerTestWorkspace.Create(static files => { });
        File.WriteAllBytes(
            Path.Combine(workspace.AssetRoot, "audio", "theme.ogg"),
            Encoding.ASCII.GetBytes("NOPE not an ogg container")
        );

        var result = Compile(workspace);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic =>
            diagnostic.Code == CompileDiagnosticCodes.AudioInvalid
        );
    }

    /// <summary>A failed compile leaves no target file behind.</summary>
    [Fact]
    public void Compile_failure_leaves_no_target_file()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = files
                .Authoring[CompilerTestWorkspace.DefinitionsPath]
                .Replace("\"maxStack\": 99", "\"maxStack\": 0", StringComparison.Ordinal)
        );
        var output = Path.Combine(workspace.Root, "out", "failed.cbz");

        var result = workspace.Compile(outputPath: output);

        Assert.False(result.Success);
        Assert.False(File.Exists(output));
        Assert.False(File.Exists(output + ".tmp"));
    }

    /// <summary>A compile without an output path reports no bundle path.</summary>
    [Fact]
    public void Compile_without_an_output_path_has_no_bundle_path()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var result = Compile(workspace);

        Assert.True(result.Success, CompilerTestWorkspace.Describe(result));
        Assert.Null(result.BundlePath);
        Assert.NotEqual(ContentHash.Empty, result.BundleHash);
    }

    /// <summary>An output path that cannot be replaced is a write-failed diagnostic.</summary>
    [Fact]
    public void Compile_reports_an_unwritable_output_path()
    {
        using var workspace = CompilerTestWorkspace.Create();

        // The target exists but is a directory, so the atomic rename cannot replace it.
        var result = workspace.Compile(outputPath: workspace.Root);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static diagnostic => diagnostic.Code == CompileDiagnosticCodes.WriteFailed);
        Assert.False(File.Exists(workspace.Root + ".tmp"));
    }

    /// <summary>Strict mode never changes bundle bytes when there are no warnings.</summary>
    [Fact]
    public void Strict_and_non_strict_mode_emit_identical_bytes()
    {
        using var workspace = CompilerTestWorkspace.Create();
        var strictOutput = Path.Combine(workspace.Root, "strict.cbz");
        var relaxedOutput = Path.Combine(workspace.Root, "relaxed.cbz");

        var strict = workspace.Compile(strict: true, outputPath: strictOutput);
        var relaxed = workspace.Compile(strict: false, outputPath: relaxedOutput);

        Assert.True(strict.Success, CompilerTestWorkspace.Describe(strict));
        Assert.True(relaxed.Success, CompilerTestWorkspace.Describe(relaxed));
        Assert.Equal(strict.BundleHash, relaxed.BundleHash);
        Assert.Equal(File.ReadAllBytes(strictOutput), File.ReadAllBytes(relaxedOutput));
    }

    /// <summary>The compiler uses the shared schema identity helper.</summary>
    [Fact]
    public void Schema_hash_uses_the_shared_content_identity()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var result = Compile(workspace);

        Assert.True(result.Success, CompilerTestWorkspace.Describe(result));
        Assert.Equal(ContentSchemaIdentity.Compute(CompilerTestWorkspace.SchemaVersion), result.SchemaHash);
    }

    /// <summary>Renaming authoring files does not change the bundle hash.</summary>
    [Fact]
    public void Bundle_hash_is_independent_of_authoring_file_names()
    {
        using var baseline = CompilerTestWorkspace.Create();
        using var renamed = CompilerTestWorkspace.Create(static files =>
        {
            Rename(files.Authoring, CompilerTestWorkspace.DefinitionsPath, "definitions/heart.json");
            Rename(files.Authoring, CompilerTestWorkspace.FirstMapPath, "maps/level-one.json");
            Rename(files.Authoring, CompilerTestWorkspace.SecondMapPath, "maps/level-two.json");
            Rename(files.Authoring, CompilerTestWorkspace.LocalizationPath, "localization/english.json");
            Rename(files.Authoring, CompilerTestWorkspace.UiPath, "ui/panel.json");
        });

        var first = baseline.CompileToBytes();
        var second = renamed.CompileToBytes();

        Assert.Equal(first.Result.BundleHash, second.Result.BundleHash);
        Assert.Equal(first.Bytes, second.Bytes);
    }

    /// <summary>No diagnostic message or source contains a host path.</summary>
    [Fact]
    public void Diagnostics_never_contain_a_host_path()
    {
        using var workspace = CompilerTestWorkspace.Create(static files => files.Assets.Remove("textures/icon.png"));

        var result = Compile(workspace);

        Assert.False(result.Success);
        AssertDiagnosticsContainNoAbsolutePath(result, workspace.Root, workspace.AuthoringRoot, workspace.AssetRoot);
    }

    private static ContentCompileResult Compile(CompilerTestWorkspace workspace) =>
        ContentCompiler.Compile(
            new ContentCompileRequest(
                workspace.AuthoringRoot,
                workspace.AssetRoot,
                CompilerTestWorkspace.Revision,
                CompilerTestWorkspace.SchemaVersion
            )
        );

    private static bool IsInvalidValue(Diagnostic diagnostic) =>
        diagnostic.Code == CompileDiagnosticCodes.InvalidValue && diagnostic.Severity == DiagnosticSeverity.Error;

    private static string ReplaceFirst(string text, string oldValue, string newValue)
    {
        var index = text.IndexOf(oldValue, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The fixture no longer contains '{oldValue}'.");
        return string.Concat(text.AsSpan(0, index), newValue, text.AsSpan(index + oldValue.Length));
    }

    private static void Rename(SortedDictionary<string, string> files, string from, string to)
    {
        var content = files[from];
        files.Remove(from);
        files[to] = content;
    }

    private static void AssertDiagnosticsContainNoAbsolutePath(
        ContentCompileResult result,
        params string[] absolutePaths
    )
    {
        foreach (var diagnostic in result.Diagnostics)
        {
            foreach (var path in absolutePaths)
            {
                Assert.DoesNotContain(path, diagnostic.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(path, diagnostic.Source ?? string.Empty, StringComparison.Ordinal);
            }

            Assert.DoesNotContain(Path.GetTempPath(), diagnostic.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(Path.GetTempPath(), diagnostic.Source ?? string.Empty, StringComparison.Ordinal);
        }
    }
}
