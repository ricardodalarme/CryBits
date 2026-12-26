using CryBits.Contracts.Movement;
using System.Linq;
using CryBits.CodeGen.Snapshots;
using CryBits.Contracts.Components;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace CryBits.CodeGen.Tests;

public sealed class SnapshotCodecGeneratorTests
{
    private const string TriggerSource = """
        namespace CryBits.Server.Replication;
        public sealed class SnapshotComponentSetWriter { }
        """;

    private static CSharpCompilation Compile(params string[] sources) => CSharpCompilation.Create(
        "CryBits.Server.TestFixture",
        sources.Select((source, index) => CSharpSyntaxTree.ParseText(source, path: $"File{index}.cs")),
        MetadataReferences.All
            .Append(MetadataReference.CreateFromFile(typeof(Position).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(CryBits.Core.Ids.AssetId).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(CryBits.Content.Definitions.ItemDefinition).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(CryBits.Networking.Snapshots.SnapshotComponentId).Assembly.Location)),
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static GeneratorDriver Driver() => CSharpGeneratorDriver.Create(
        [new SnapshotCodecGenerator().AsSourceGenerator()]);

    [Fact]
    public void Generates_snapshot_component_body_codec_with_delta_and_owner_metadata()
    {
        var token = TestContext.Current.CancellationToken;
        Driver().RunGeneratorsAndUpdateCompilation(
            Compile(TriggerSource),
            out var output,
            out var diagnostics,
            token);

        Assert.Empty(diagnostics);
        var generated = Assert.Single(output.SyntaxTrees, t => t.FilePath.EndsWith("SnapshotComponentBodyCodec.g.cs", System.StringComparison.Ordinal));
        var text = generated.GetText(token).ToString();
        Assert.Contains("WriteInventoryDelta", text, System.StringComparison.Ordinal);
        Assert.Contains("TryReadInventoryDelta", text, System.StringComparison.Ordinal);
        Assert.Contains("IsOwnerOnlyComponent", text, System.StringComparison.Ordinal);
        Assert.Contains("WriteActiveStatuses", text, System.StringComparison.Ordinal);
        Assert.Contains("ReplicatedComponentCount = 23", text, System.StringComparison.Ordinal);
        Assert.Contains("Position(", text, System.StringComparison.Ordinal);
        Assert.Empty(output.GetDiagnostics(token).Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Emits_nothing_when_trigger_type_is_not_declared_in_current_assembly()
    {
        var token = TestContext.Current.CancellationToken;
        var result = Driver().RunGenerators(Compile("public sealed class Unrelated { }"), token).GetRunResult();

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.GeneratedTrees);
    }
}
