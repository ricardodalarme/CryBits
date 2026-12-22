using System.Collections.Immutable;
using CryBits.CodeGen.Tests.Harness;
using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Tests;

/// <summary>Harness invariants: no real protocol reference, caching, and unreadable files.</summary>
public sealed class ProtocolHarnessTests
{
    [Fact]
    public void MetadataReferences_DoNotContainTheRealProtocolAssembly()
    {
        foreach (MetadataReference reference in MetadataReferences.All)
        {
            string? path = reference.Display;
            Assert.False(
                path is not null && path.EndsWith("CryBits.Networking.dll", StringComparison.Ordinal),
                "In-memory compilations must not reference CryBits.Networking: " + path);
        }
    }

    [Fact]
    public void GeneratedSource_DoesNotProduceCS0436()
    {
        GeneratorRun run = GeneratorHarness.Run(("schemas/golden.cbs", TestSchemas.Golden));
        CompiledProtocol compiled = CompiledProtocol.Create(run.Source);

        Assert.DoesNotContain(compiled.Diagnostics, static diagnostic => diagnostic.Id == "CS0436");
    }

    [Fact]
    public void UnreadableSchema_ReportsCBG001InsteadOfAnEmptySchema()
    {
        ImmutableArray<AdditionalText> files = ImmutableArray.Create<AdditionalText>(
            new UnreadableAdditionalText("schemas/unreadable.cbs"));

        GeneratorRun run = GeneratorHarness.RunAdditionalTexts(files);

        var diagnostics = run.DiagnosticsWithId("CBG001");
        Assert.NotEmpty(diagnostics);
        Assert.Contains(
            diagnostics,
            static diagnostic => diagnostic.GetMessage().Contains("could not be read", StringComparison.Ordinal));
        Assert.Empty(run.Sources);
    }

    [Fact]
    public void SecondRunWithUnchangedInputs_ReusesCachedOutput()
    {
        IncrementalRun run = GeneratorHarness.RunTwice(("schemas/golden.cbs", TestSchemas.Golden));

        Assert.Equal(run.First.Source, run.Second.Source);
        Assert.NotEmpty(run.OutputReasons);
        Assert.All(run.OutputReasons, static reason => Assert.Equal(IncrementalStepRunReason.Cached, reason));
    }

    [Fact]
    public void ChangedSchemaText_ProducesNewOutput()
    {
        const string first = """
            message Ping (id = 1, channel = control) {
                1: u8 value;
            }
            """;
        const string second = """
            message Ping (id = 1, channel = control) {
                1: u16 value;
            }
            """;

        Assert.NotEqual(
            GeneratorHarness.Run(("schemas/ping.cbs", first)).Source,
            GeneratorHarness.Run(("schemas/ping.cbs", second)).Source);
    }
}
