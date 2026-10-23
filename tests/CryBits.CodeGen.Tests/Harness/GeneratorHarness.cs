using System.Collections.Immutable;
using System.Reflection;
using CryBits.Core.Hashing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CryBits.CodeGen.Tests.Harness;

/// <summary>Symbol references used by every in-memory compilation in the tests.</summary>
internal static class MetadataReferences
{
    internal static readonly ImmutableArray<MetadataReference> All = Create();

    private static ImmutableArray<MetadataReference> Create()
    {
        var paths = new SortedSet<string>(System.StringComparer.Ordinal);

        string trustedAssemblies = (string?)System.AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new System.InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is not available.");
        foreach (string path in trustedAssemblies.Split(System.IO.Path.PathSeparator))
        {
            if (path.EndsWith(".dll", System.StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(path))
            {
                paths.Add(path);
            }
        }

        paths.Add(typeof(ContentHash).Assembly.Location);
        paths.Add(Assembly.Load("CryBits.Protocol").Location);

        var references = ImmutableArray.CreateBuilder<MetadataReference>(paths.Count);
        foreach (string path in paths)
        {
            references.Add(MetadataReference.CreateFromFile(path));
        }

        return references.ToImmutable();
    }
}

/// <summary>The result of one generator run.</summary>
internal sealed class GeneratorRun
{
    internal GeneratorRun(ImmutableArray<GeneratedSourceResult> sources, ImmutableArray<Diagnostic> diagnostics)
    {
        Sources = sources;
        Diagnostics = diagnostics;
    }

    internal ImmutableArray<GeneratedSourceResult> Sources { get; }

    internal ImmutableArray<Diagnostic> Diagnostics { get; }

    internal string Source
    {
        get
        {
            if (Sources.Length == 0)
            {
                throw new System.InvalidOperationException("The generator produced no source.");
            }

            return Sources[0].SourceText.ToString();
        }
    }

    internal ImmutableArray<Diagnostic> DiagnosticsWithId(string id)
    {
        var builder = ImmutableArray.CreateBuilder<Diagnostic>();
        for (int i = 0; i < Diagnostics.Length; i++)
        {
            if (Diagnostics[i].Id == id)
            {
                builder.Add(Diagnostics[i]);
            }
        }

        return builder.ToImmutable();
    }
}

/// <summary>Runs the wire generator in memory over schema text.</summary>
internal static class GeneratorHarness
{
    internal static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(LanguageVersion.Preview);

    internal static GeneratorRun Run(params (string Path, string Text)[] files)
    {
        var additionalTexts = ImmutableArray.CreateBuilder<AdditionalText>(files.Length);
        for (int i = 0; i < files.Length; i++)
        {
            additionalTexts.Add(new InMemoryAdditionalText(files[i].Path, files[i].Text));
        }

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new ProtocolGenerator().AsSourceGenerator() },
            additionalTexts.ToImmutable(),
            ParseOptions,
            optionsProvider: null,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        var compilation = CSharpCompilation.Create(
            "ProtocolGeneratorHarness",
            references: MetadataReferences.All);

        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult result = driver.GetRunResult();
        return new GeneratorRun(result.Results[0].GeneratedSources, result.Diagnostics);
    }
}
