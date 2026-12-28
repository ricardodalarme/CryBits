using CryBits.Content.Pipeline.Scripts;

namespace CryBits.Content.Pipeline.Tests.Scripts;

/// <summary>
/// A tiny script API compiled in memory for tests, matching the shape the real event API will have.
/// </summary>
internal static class ScriptTestApi
{
    /// <summary>The API source compiled into a reference image.</summary>
    internal const string Source = """
        namespace Api;

        public sealed class EventScriptAttribute(string id) : System.Attribute
        {
            public string Id => id;
        }

        public sealed class EventContext(int level)
        {
            public int Level => level;
            public void Say(string text) { }
            public void Give(string item) { }
        }
        """;

    private static readonly Lazy<ScriptReferenceAssembly> CachedReference = new(CompileReference);
    private static readonly Lazy<ScriptCompiler> Compiler = new(static () => new ScriptCompiler());

    /// <summary>The compiled test API reference, shared by the tests.</summary>
    internal static ScriptReferenceAssembly Reference => CachedReference.Value;

    /// <summary>A warm compiler shared by the tests.</summary>
    internal static ScriptCompiler SharedCompiler => Compiler.Value;

    private static ScriptReferenceAssembly CompileReference()
    {
        var compiler = new ScriptCompiler();
        var result = compiler.Compile(
            new ScriptCompilationRequest([new ScriptSource("ScriptTestApi.cs", Source)])
            {
                AssemblyName = "CryBits.ScriptTestApi",
            }
        );
        Assert.True(result.Success, Describe(result));
        return new ScriptReferenceAssembly("CryBits.ScriptTestApi.dll", result.AssemblyBytes);
    }

    /// <summary>Formats the diagnostics of a failed result.</summary>
    internal static string Describe(ScriptCompilationResult result) =>
        string.Join(
            Environment.NewLine,
            result.Diagnostics.Select(static diagnostic =>
                $"{diagnostic.FilePath}:{diagnostic.Line}:{diagnostic.Column} {diagnostic.Code} {diagnostic.Message} {diagnostic.Suggestion}"
            )
        );
}

/// <summary>Records whether a compiled script assembly was loaded into the test process.</summary>
public static class ScriptLoadProbe
{
    private static int Counter;

    /// <summary>The number of times <see cref="Touch"/> was called.</summary>
    public static int Count => Volatile.Read(ref Counter);

    /// <summary>Records that the compiled script was loaded and executed.</summary>
    public static void Touch() => Interlocked.Increment(ref Counter);
}

/// <summary>A throwaway scripts directory.</summary>
internal sealed class ScriptTestDirectory : IDisposable
{
    private ScriptTestDirectory(string root)
    {
        Root = root;
    }

    /// <summary>The absolute directory path.</summary>
    internal string Root { get; }

    /// <summary>Creates an empty temporary directory.</summary>
    internal static ScriptTestDirectory Create() =>
        new(Path.Combine(Path.GetTempPath(), "crybits-scripts-" + Guid.NewGuid().ToString("N")));

    /// <summary>Writes one script file under the directory.</summary>
    internal void Write(string relativePath, string text)
    {
        var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}

/// <summary>A request factory shared by the script compiler tests.</summary>
internal static class ScriptRequests
{
    /// <summary>The valid chest script used by several tests.</summary>
    internal const string MagicChest = """
        using Api;

        [EventScript("magic_chest")]
        public static class MagicChest
        {
            public static void Open(EventContext e)
            {
                if (e.Level < 10)
                {
                    e.Say("locked");
                    return;
                }

                e.Give("iron_sword");
            }
        }
        """;

    /// <summary>Builds a request with one script and the test API reference.</summary>
    internal static ScriptCompilationRequest One(
        string text,
        ScriptReferenceAssembly reference,
        string path = "MagicChest.cs"
    ) => new([new ScriptSource(path, text)]) { References = [reference] };
}
