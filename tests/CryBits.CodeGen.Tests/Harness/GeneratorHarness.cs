using System.Collections.Generic;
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
            if (!path.EndsWith(".dll", System.StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(path))
            {
                continue;
            }

            // TRUSTED_PLATFORM_ASSEMBLIES includes this test project's own project
            // references, among them CryBits.Networking. Skip it explicitly: it holds
            // the same generated types once protocol/*.cbs exists.
            if (string.Equals(System.IO.Path.GetFileName(path), "CryBits.Networking.dll", System.StringComparison.Ordinal))
            {
                continue;
            }

            paths.Add(path);
        }

        paths.Add(typeof(ContentHash).Assembly.Location);

        // The real CryBits.Networking assembly is deliberately absent. It will contain
        // the same generated types once protocol/*.cbs exists, and importing it here
        // would make every in-memory comparison report CS0436. The project reference
        // stays for the assembly-load smoke test only.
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

/// <summary>Two consecutive generator runs over the same inputs.</summary>
internal sealed class IncrementalRun
{
    internal IncrementalRun(GeneratorRun first, GeneratorRun second, ImmutableArray<IncrementalStepRunReason> outputReasons)
    {
        First = first;
        Second = second;
        OutputReasons = outputReasons;
    }

    internal GeneratorRun First { get; }

    internal GeneratorRun Second { get; }

    internal ImmutableArray<IncrementalStepRunReason> OutputReasons { get; }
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

        return RunAdditionalTexts(additionalTexts.ToImmutable());
    }

    internal static GeneratorRun RunAdditionalTexts(ImmutableArray<AdditionalText> additionalTexts)
    {
        GeneratorDriver driver = CreateDriver(additionalTexts);
        driver = driver.RunGenerators(CreateCompilation());
        return ToRun(driver.GetRunResult());
    }

    internal static IncrementalRun RunTwice(params (string Path, string Text)[] files)
    {
        var additionalTexts = ImmutableArray.CreateBuilder<AdditionalText>(files.Length);
        for (int i = 0; i < files.Length; i++)
        {
            additionalTexts.Add(new InMemoryAdditionalText(files[i].Path, files[i].Text));
        }

        GeneratorDriver driver = CreateDriver(additionalTexts.ToImmutable());
        CSharpCompilation compilation = CreateCompilation();

        driver = driver.RunGenerators(compilation);
        GeneratorRun first = ToRun(driver.GetRunResult());

        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult secondResult = driver.GetRunResult();
        GeneratorRun second = ToRun(secondResult);

        var reasons = ImmutableArray.CreateBuilder<IncrementalStepRunReason>();
        foreach (KeyValuePair<string, ImmutableArray<IncrementalGeneratorRunStep>> step in
            secondResult.Results[0].TrackedOutputSteps)
        {
            ImmutableArray<IncrementalGeneratorRunStep> runSteps = step.Value;
            for (int s = 0; s < runSteps.Length; s++)
            {
                ImmutableArray<(object Value, IncrementalStepRunReason Reason)> outputs = runSteps[s].Outputs;
                for (int o = 0; o < outputs.Length; o++)
                {
                    reasons.Add(outputs[o].Reason);
                }
            }
        }

        return new IncrementalRun(first, second, reasons.ToImmutable());
    }

    internal static GeneratorDriver CreateDriver(ImmutableArray<AdditionalText> additionalTexts)
    {
        return CSharpGeneratorDriver.Create(
            new[] { new ProtocolGenerator().AsSourceGenerator() },
            additionalTexts,
            ParseOptions,
            optionsProvider: null,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
    }

    private static CSharpCompilation CreateCompilation()
    {
        return CSharpCompilation.Create(
            "ProtocolGeneratorHarness",
            references: MetadataReferences.All);
    }

    private static GeneratorRun ToRun(GeneratorDriverRunResult result)
    {
        return new GeneratorRun(result.Results[0].GeneratedSources, result.Diagnostics);
    }
}
