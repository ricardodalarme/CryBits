using CryBits.Content.Pipeline.Scripts;
using CryBits.Core.Diagnostics;
using System.Globalization;
using System.Text;

namespace CryBits.Content.Pipeline.Tests.Scripts;

/// <summary>
/// Compilation, determinism, diagnostics, and reference-assembly tests for the script compiler.
/// </summary>
public sealed class ScriptCompilerTests
{
    /// <summary>The chest script compiles against the test API with no diagnostic.</summary>
    [Fact]
    public void Compile_accepts_a_valid_script()
    {
        var reference = ScriptTestApi.CompileReference();
        var compiler = new ScriptCompiler();

        var result = compiler.Compile(ScriptRequests.One(ScriptRequests.MagicChest, reference));

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.Empty(result.Diagnostics);
        Assert.NotEmpty(result.AssemblyBytes);
        Assert.False(result.FromCache);
    }

    /// <summary>Two compiles of the same request produce the same bytes.</summary>
    [Fact]
    public void Compile_is_byte_deterministic()
    {
        var reference = ScriptTestApi.CompileReference();
        var compiler = new ScriptCompiler();
        var request = ScriptRequests.One(ScriptRequests.MagicChest, reference);

        var first = compiler.Compile(request);
        var second = compiler.Compile(request);

        Assert.True(first.Success, ScriptTestApi.Describe(first));
        Assert.Equal(first.AssemblyBytes, second.AssemblyBytes);
    }

    /// <summary>Two independent compilers produce the same bytes.</summary>
    [Fact]
    public void Compile_is_deterministic_across_compilers()
    {
        var reference = ScriptTestApi.CompileReference();
        var request = ScriptRequests.One(ScriptRequests.MagicChest, reference);

        var first = new ScriptCompiler().Compile(request);
        var second = new ScriptCompiler().Compile(request);

        Assert.True(first.Success, ScriptTestApi.Describe(first));
        Assert.Equal(first.AssemblyBytes, second.AssemblyBytes);
    }

    /// <summary>The source order does not change the emitted bytes.</summary>
    [Fact]
    public void Compile_is_independent_of_source_order()
    {
        var reference = ScriptTestApi.CompileReference();
        var compiler = new ScriptCompiler();
        var request = new ScriptCompilationRequest(
        [
            new ScriptSource("b.cs", "using Api; public static class B { public static void Run() { } }"),
            new ScriptSource("a.cs", "using Api; public static class A { public static void Run() { } }"),
        ])
        {
            References = [reference],
        };
        var reversed = new ScriptCompilationRequest(
        [
            new ScriptSource("a.cs", "using Api; public static class A { public static void Run() { } }"),
            new ScriptSource("b.cs", "using Api; public static class B { public static void Run() { } }"),
        ])
        {
            References = [reference],
        };

        var first = compiler.Compile(request);
        var second = compiler.Compile(reversed);

        Assert.True(first.Success, ScriptTestApi.Describe(first));
        Assert.Equal(first.AssemblyBytes, second.AssemblyBytes);
    }

    /// <summary>Compilation does not depend on the ambient culture.</summary>
    [Fact]
    public void Compile_is_culture_invariant()
    {
        var reference = ScriptTestApi.CompileReference();
        var request = ScriptRequests.One(ScriptRequests.MagicChest, reference);
        var expected = new ScriptCompiler().Compile(request).AssemblyBytes;

        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            CultureInfo.CurrentUICulture = new CultureInfo("tr-TR");
            var actual = new ScriptCompiler().Compile(request).AssemblyBytes;
            Assert.Equal(expected, actual);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    /// <summary>The emitted assembly carries no script path or debug file name.</summary>
    [Fact]
    public void Compile_does_not_embed_source_paths()
    {
        var reference = ScriptTestApi.CompileReference();
        var result = new ScriptCompiler().Compile(
            ScriptRequests.One(ScriptRequests.MagicChest, reference, "scripts/MagicChest.cs"));

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        var text = Encoding.UTF8.GetString(result.AssemblyBytes.AsSpan());
        Assert.DoesNotContain("scripts/MagicChest.cs", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MagicChest.cs", text, StringComparison.Ordinal);
    }

    /// <summary>A typo names the file, line, column, and the likely member.</summary>
    [Fact]
    public void Compile_reports_typo_with_location_and_suggestion()
    {
        var reference = ScriptTestApi.CompileReference();
        var compiler = new ScriptCompiler();
        var source = ScriptRequests.MagicChest.Replace("e.Level < 10", "e.Levl < 10", StringComparison.Ordinal);

        var result = compiler.Compile(ScriptRequests.One(source, reference, "scripts/MagicChest.cs"));

        Assert.False(result.Success);
        Assert.Empty(result.AssemblyBytes);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("CS1061", diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("scripts/MagicChest.cs", diagnostic.FilePath);
        Assert.Equal(8, diagnostic.Line);
        Assert.Equal(15, diagnostic.Column);
        Assert.NotNull(diagnostic.Suggestion);
        Assert.Contains("Level", diagnostic.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>An undefined name suggests a symbol that is in scope.</summary>
    [Fact]
    public void Compile_suggests_a_name_in_scope()
    {
        var reference = ScriptTestApi.CompileReference();
        var source = """
            using Api;

            public static class Helper
            {
                public static void Open(EventContext e)
                {
                    e.Say(Message);
                    var message = "hello";
                }
            }
            """;
        var compiler = new ScriptCompiler();

        var result = compiler.Compile(ScriptRequests.One(source, reference, "Helper.cs"));

        Assert.False(result.Success);
        var diagnostic = result.Diagnostics.Single(static item => item.Code == "CS0103");
        Assert.Equal("Helper.cs", diagnostic.FilePath);
        Assert.Equal(7, diagnostic.Line);
        Assert.NotNull(diagnostic.Suggestion);
        Assert.Contains("message", diagnostic.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>A missing scripts directory is a clear diagnostic.</summary>
    [Fact]
    public void CompileDirectory_reports_a_missing_directory()
    {
        var compiler = new ScriptCompiler();

        var result = compiler.CompileDirectory(Path.Combine(Path.GetTempPath(), "crybits-missing-" + Guid.NewGuid().ToString("N")));

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(ScriptDiagnosticCodes.SourceMissing, diagnostic.Code);
        Assert.NotNull(diagnostic.Suggestion);
    }

    /// <summary>A scripts directory compiles relative paths and ignores nothing.</summary>
    [Fact]
    public void CompileDirectory_compiles_scripts_and_reports_relative_paths()
    {
        using var directory = ScriptTestDirectory.Create();
        directory.Write("MagicChest.cs", ScriptRequests.MagicChest);
        directory.Write("shop/Helper.cs", "using Api; public static class ShopHelper { public static void Open(EventContext e) { e.Say(e.Levl.ToString()); } }");
        var reference = ScriptTestApi.CompileReference();
        var compiler = new ScriptCompiler();

        var result = compiler.CompileDirectory(directory.Root, [reference]);

        Assert.False(result.Success);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("shop/Helper.cs", diagnostic.FilePath);
        Assert.Equal(1, diagnostic.Line);
        Assert.False(string.IsNullOrEmpty(diagnostic.Suggestion));
    }

    /// <summary>A directory with only valid scripts relpaths compile to a successful result.</summary>
    [Fact]
    public void CompileDirectory_accepts_a_valid_directory()
    {
        using var directory = ScriptTestDirectory.Create();
        directory.Write("MagicChest.cs", ScriptRequests.MagicChest);
        var reference = ScriptTestApi.CompileReference();
        var compiler = new ScriptCompiler();

        var result = compiler.CompileDirectory(directory.Root, [reference]);

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.Empty(result.Diagnostics);
        Assert.NotEmpty(result.AssemblyBytes);
    }

    /// <summary>An empty reference set fails with a clear diagnostic instead of a Roslyn error.</summary>
    [Fact]
    public void Compile_reports_missing_reference_assemblies_clearly()
    {
        var compiler = new ScriptCompiler(ScriptReferenceSet.Empty);

        var result = compiler.Compile(new ScriptCompilationRequest(
            [new ScriptSource("MagicChest.cs", "public static class MagicChest { }")]));

        Assert.False(result.Success);
        Assert.Empty(result.AssemblyBytes);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(ScriptDiagnosticCodes.ReferenceMissing, diagnostic.Code);
        Assert.Contains("reference", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(diagnostic.Suggestion);
    }

    /// <summary>Loading reference assemblies from an empty directory yields an empty set.</summary>
    [Fact]
    public void ReferenceSet_from_an_empty_directory_is_empty()
    {
        using var directory = ScriptTestDirectory.Create();
        Directory.CreateDirectory(directory.Root);

        var set = ScriptReferenceSet.FromDirectory(directory.Root);

        Assert.True(set.IsEmpty);
        Assert.Throws<DirectoryNotFoundException>(() => ScriptReferenceSet.FromDirectory(directory.Root + "-missing"));
    }

    /// <summary>The engine embeds the framework reference assemblies it compiles scripts against.</summary>
    [Fact]
    public void Embedded_reference_set_contains_the_framework()
    {
        var set = ScriptReferenceSet.LoadEmbedded();

        Assert.False(set.IsEmpty);
        Assert.Contains(set.Assemblies, static reference => reference.Name == "System.Runtime.dll");
        Assert.Contains(set.Assemblies, static reference => reference.Name == "System.IO.FileSystem.dll");
        Assert.Contains(set.Assemblies, static reference => reference.Name == "System.Net.Sockets.dll");
    }

    /// <summary>Compiling a script never loads the compiled assembly into the process.</summary>
    [Fact]
    public void Compile_never_loads_the_compiled_assembly()
    {
        var probeReference = ScriptReferenceAssembly.FromFile(typeof(ScriptLoadProbe).Assembly.Location);
        var source = """
            using CryBits.Content.Pipeline.Tests.Scripts;

            public static class Loader
            {
                [System.Runtime.CompilerServices.ModuleInitializer]
                internal static void Init() => ScriptLoadProbe.Touch();
            }
            """;
        var before = ScriptLoadProbe.Count;
        var compiler = new ScriptCompiler();

        var result = compiler.Compile(new ScriptCompilationRequest(
            [new ScriptSource("Loader.cs", source)])
        {
            References = [probeReference],
        });

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.NotEmpty(result.AssemblyBytes);
        Assert.Equal(before, ScriptLoadProbe.Count);
    }
}
