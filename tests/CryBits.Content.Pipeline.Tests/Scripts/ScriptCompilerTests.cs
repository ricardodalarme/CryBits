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
        var reference = ScriptTestApi.Reference;
        var compiler = new ScriptCompiler();

        var result = compiler.Compile(ScriptRequests.One(ScriptRequests.MagicChest, reference));

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.Empty(result.Diagnostics);
        Assert.NotEmpty(result.AssemblyBytes);
        Assert.False(result.FromCache);
    }

    /// <summary>Two uncached compiles of the same request produce the same bytes.</summary>
    [Fact]
    public void Compile_is_byte_deterministic()
    {
        var reference = ScriptTestApi.Reference;
        var request = ScriptRequests.One(ScriptRequests.MagicChest, reference);

        var first = new ScriptCompiler().Compile(request);
        var second = new ScriptCompiler().Compile(request);

        Assert.True(first.Success, ScriptTestApi.Describe(first));
        Assert.True(second.Success, ScriptTestApi.Describe(second));
        Assert.False(first.FromCache);
        Assert.False(second.FromCache);
        Assert.Equal(first.AssemblyBytes, second.AssemblyBytes);
    }

    /// <summary>Two independent compilers produce the same bytes.</summary>
    [Fact]
    public void Compile_is_deterministic_across_compilers()
    {
        var reference = ScriptTestApi.Reference;
        var request = ScriptRequests.One(ScriptRequests.MagicChest, reference);

        var first = new ScriptCompiler().Compile(request);
        var second = new ScriptCompiler().Compile(request);

        Assert.True(first.Success, ScriptTestApi.Describe(first));
        Assert.Equal(first.AssemblyBytes, second.AssemblyBytes);
    }

    /// <summary>A checkout with CRLF emits the same bytes, also for a literal that spans lines.</summary>
    [Fact]
    public void Line_endings_of_script_files_do_not_change_the_assembly()
    {
        const string source = "public static class A\n{\n    public const string Text = @\"one\ntwo\";\n}\n";
        using var lineFeeds = ScriptTestDirectory.Create();
        using var windows = ScriptTestDirectory.Create();
        lineFeeds.Write("a.cs", source);
        windows.Write("a.cs", source.ReplaceLineEndings("\r\n"));

        var first = new ScriptCompiler().CompileDirectory(lineFeeds.Root);
        var second = new ScriptCompiler().CompileDirectory(windows.Root);

        Assert.True(first.Success, ScriptTestApi.Describe(first));
        Assert.Equal(first.AssemblyBytes, second.AssemblyBytes);
    }

    /// <summary>The source order does not change the emitted bytes.</summary>
    [Fact]
    public void Compile_is_independent_of_source_order()
    {
        var reference = ScriptTestApi.Reference;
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
        var reference = ScriptTestApi.Reference;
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

    /// <summary>Code whose result differs between runs or machines, or runs outside the tick, is refused.</summary>
    [Theory]
    [InlineData("static int M(string s) => s.GetHashCode();")]
    [InlineData("static int M(object o) => o.GetHashCode();")]
    [InlineData("static object M(int[] v) => System.Linq.Enumerable.Shuffle(v);")]
    [InlineData("static string M(string s) => s.ToUpper();")]
    [InlineData("static int M(string a, string b) => string.Compare(a, b);")]
    [InlineData("static int M(string a, string b) => a.CompareTo(b);")]
    [InlineData("[System.Runtime.CompilerServices.ModuleInitializer] internal static void M() { }")]
    [InlineData("~Probe() { }")]
    [InlineData("static extern void M();")]
    public void Compile_refuses_nondeterministic_and_off_tick_code(string member)
    {
        var source = $"public class Probe {{ {member} }}";

        var result = new ScriptCompiler().Compile(ScriptRequests.One(source, ScriptTestApi.Reference, "Probe.cs"));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code.StartsWith("content.script.blocked.", StringComparison.Ordinal));
    }

    /// <summary>The emitted assembly carries no script path or debug file name.</summary>
    [Fact]
    public void Compile_does_not_embed_source_paths()
    {
        var reference = ScriptTestApi.Reference;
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
        var reference = ScriptTestApi.Reference;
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
        var reference = ScriptTestApi.Reference;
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
        var reference = ScriptTestApi.Reference;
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
        var reference = ScriptTestApi.Reference;
        var compiler = new ScriptCompiler();

        var result = compiler.CompileDirectory(directory.Root, [reference]);

        Assert.True(result.Success, ScriptTestApi.Describe(result));
        Assert.Empty(result.Diagnostics);
        Assert.NotEmpty(result.AssemblyBytes);

        var cached = compiler.CompileDirectory(directory.Root, [reference]);
        Assert.True(cached.Success, ScriptTestApi.Describe(cached));
        Assert.True(cached.FromCache);
        Assert.Equal(result.AssemblyBytes, cached.AssemblyBytes);
    }

    /// <summary>A second identical compile reuses the cached result instead of emitting again.</summary>
    [Fact]
    public void Compile_second_identical_request_is_cached()
    {
        var reference = ScriptTestApi.Reference;
        var compiler = new ScriptCompiler();
        var request = ScriptRequests.One(ScriptRequests.MagicChest, reference);

        var first = compiler.Compile(request);
        var second = compiler.Compile(request);

        Assert.True(first.Success, ScriptTestApi.Describe(first));
        Assert.False(first.FromCache);
        Assert.True(second.Success, ScriptTestApi.Describe(second));
        Assert.True(second.FromCache);
        Assert.Equal(first.AssemblyBytes, second.AssemblyBytes);
        Assert.Equal(first.Diagnostics, second.Diagnostics);
    }

    /// <summary>Editing a source recompiles incrementally and returns to the same bytes when fixed.</summary>
    [Fact]
    public void Compile_changed_source_recompiles_and_restores_the_same_bytes()
    {
        var reference = ScriptTestApi.Reference;
        var compiler = new ScriptCompiler();
        var good = compiler.Compile(ScriptRequests.One(ScriptRequests.MagicChest, reference));
        Assert.True(good.Success, ScriptTestApi.Describe(good));

        var typo = ScriptRequests.MagicChest.Replace("e.Level < 10", "e.Levl < 10", StringComparison.Ordinal);
        var broken = compiler.Compile(ScriptRequests.One(typo, reference));
        Assert.False(broken.Success);
        Assert.False(broken.FromCache);
        Assert.Contains(broken.Diagnostics, static diagnostic => diagnostic.Code == "CS1061");

        var fixedResult = compiler.Compile(ScriptRequests.One(ScriptRequests.MagicChest, reference));
        Assert.True(fixedResult.Success, ScriptTestApi.Describe(fixedResult));
        Assert.False(fixedResult.FromCache);
        Assert.Equal(good.AssemblyBytes, fixedResult.AssemblyBytes);
    }

    /// <summary>A changed assembly name or reference set is not served from the cache.</summary>
    [Fact]
    public void Compile_cache_is_invalidated_by_references_and_assembly_name()
    {
        var reference = ScriptTestApi.Reference;
        var compiler = new ScriptCompiler();
        var source = new ScriptSource("MagicChest.cs", ScriptRequests.MagicChest);
        var first = compiler.Compile(new ScriptCompilationRequest([source]) { References = [reference] });
        Assert.True(first.Success, ScriptTestApi.Describe(first));

        var renamed = compiler.Compile(new ScriptCompilationRequest([source])
        {
            References = [reference],
            AssemblyName = "OtherScripts",
        });
        Assert.True(renamed.Success, ScriptTestApi.Describe(renamed));
        Assert.False(renamed.FromCache);
        Assert.NotEqual(first.AssemblyBytes, renamed.AssemblyBytes);

        var withoutApi = compiler.Compile(new ScriptCompilationRequest([source]));
        Assert.False(withoutApi.Success);
        Assert.False(withoutApi.FromCache);
        Assert.Contains(
            withoutApi.Diagnostics,
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error
                && diagnostic.Code.StartsWith("CS", StringComparison.Ordinal));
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
                static Loader() => ScriptLoadProbe.Touch();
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

    /// <summary>Two identical references with the same image are deduplicated by content.</summary>
    [Fact]
    public void Compile_deduplicates_identical_references()
    {
        var reference = ScriptTestApi.Reference;
        var source = new ScriptSource("MagicChest.cs", ScriptRequests.MagicChest);
        var single = new ScriptCompiler().Compile(new ScriptCompilationRequest([source]) { References = [reference] });
        Assert.True(single.Success, ScriptTestApi.Describe(single));

        var sameName = new ScriptReferenceAssembly(reference.Name, reference.Image);
        var repeated = new ScriptCompiler().Compile(new ScriptCompilationRequest([source])
        {
            References = [reference, sameName],
        });
        Assert.True(repeated.Success, ScriptTestApi.Describe(repeated));
        Assert.Equal(single.AssemblyBytes, repeated.AssemblyBytes);

        var sameImage = new ScriptReferenceAssembly("Alias.dll", reference.Image);
        var aliased = new ScriptCompiler().Compile(new ScriptCompilationRequest([source])
        {
            References = [reference, sameImage],
        });
        Assert.True(aliased.Success, ScriptTestApi.Describe(aliased));
        Assert.Equal(single.AssemblyBytes, aliased.AssemblyBytes);
    }

    /// <summary>Two references with the same name and different images are rejected.</summary>
    [Fact]
    public void Compile_rejects_conflicting_reference_images()
    {
        var reference = ScriptTestApi.Reference;
        var changedImage = reference.Image.SetItem(
            reference.Image.Length - 1,
            (byte)(reference.Image[reference.Image.Length - 1] ^ 0xFF));
        var conflicting = new ScriptReferenceAssembly(reference.Name, changedImage);
        var request = new ScriptCompilationRequest([new ScriptSource("MagicChest.cs", ScriptRequests.MagicChest)])
        {
            References = [reference, conflicting],
        };

        var result = new ScriptCompiler().Compile(request);

        Assert.False(result.Success);
        Assert.Empty(result.AssemblyBytes);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(ScriptDiagnosticCodes.InvalidReference, diagnostic.Code);
        Assert.NotNull(diagnostic.Suggestion);
    }

    /// <summary>The embedded reference set is loaded once and shared.</summary>
    [Fact]
    public void Embedded_reference_set_is_cached()
    {
        var first = ScriptReferenceSet.LoadEmbedded();
        var second = ScriptReferenceSet.LoadEmbedded();

        Assert.Same(first, second);
    }

    /// <summary>The embedded reference set excludes Microsoft.CSharp.</summary>
    [Fact]
    public void Embedded_reference_set_excludes_microsoft_csharp()
    {
        var set = ScriptReferenceSet.LoadEmbedded();

        Assert.DoesNotContain(
            set.Assemblies,
            static reference => string.Equals(reference.Name, "Microsoft.CSharp.dll", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A reference set refuses Microsoft.CSharp and a directory scan skips it.</summary>
    [Fact]
    public void Reference_set_rejects_microsoft_csharp()
    {
        var image = ScriptTestApi.Reference.Image;

        Assert.Throws<ArgumentException>(() => new ScriptReferenceSet(
            [new ScriptReferenceAssembly("Microsoft.CSharp.dll", image)]));

        using var directory = ScriptTestDirectory.Create();
        Directory.CreateDirectory(directory.Root);
        File.WriteAllBytes(Path.Combine(directory.Root, "Microsoft.CSharp.dll"), image.ToArray());
        var set = ScriptReferenceSet.FromDirectory(directory.Root);
        Assert.True(set.IsEmpty);
    }

    /// <summary>A missing type suggests a visible type with a similar name.</summary>
    [Fact]
    public void Compile_suggests_a_missing_type()
    {
        var source = """
            using Api;

            public static class Helper
            {
                public static void Open(EvntContext e)
                {
                }
            }
            """;

        var result = new ScriptCompiler().Compile(
            ScriptRequests.One(source, ScriptTestApi.Reference, "Helper.cs"));

        Assert.False(result.Success);
        var diagnostic = result.Diagnostics.Single(static item => item.Code == "CS0246");
        Assert.Equal("Helper.cs", diagnostic.FilePath);
        Assert.NotNull(diagnostic.Suggestion);
        Assert.Contains("EventContext", diagnostic.Suggestion, StringComparison.Ordinal);
    }

    /// <summary>A missing semicolon carries a fix suggestion.</summary>
    [Fact]
    public void Compile_suggests_a_semicolon()
    {
        var source = """
            using Api;

            public static class Helper
            {
                public static void Open(EventContext e)
                {
                    e.Say("hi")
                }
            }
            """;

        var result = new ScriptCompiler().Compile(
            ScriptRequests.One(source, ScriptTestApi.Reference, "Helper.cs"));

        Assert.False(result.Success);
        var diagnostic = result.Diagnostics.Single(static item => item.Code == "CS1002");
        Assert.Equal("Helper.cs", diagnostic.FilePath);
        Assert.NotNull(diagnostic.Suggestion);
        Assert.Contains(";", diagnostic.Suggestion, StringComparison.Ordinal);
    }
}
