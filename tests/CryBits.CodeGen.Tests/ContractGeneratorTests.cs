using CryBits.Contracts.Modules;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CryBits.CodeGen.Tests;

public sealed class ContractGeneratorTests
{
    private const string Good = """
        using CryBits.Contracts.Modules;
        [Command("mygame.say")]
        public readonly partial record struct Say(string Text);
        """;

    private static CSharpCompilation Compile(params string[] sources) =>
        CSharpCompilation.Create(
            "game",
            sources.Select(s => CSharpSyntaxTree.ParseText(s, path: $"File{s.Length}.cs")),
            MetadataReferences.All.Append(MetadataReference.CreateFromFile(typeof(CommandAttribute).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

    private static CSharpGeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create(
            [new ContractGenerator().AsSourceGenerator()],
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true
            )
        );

    [Fact]
    public void The_generated_serializer_compiles()
    {
        Driver()
            .RunGeneratorsAndUpdateCompilation(
                Compile(Good),
                out var output,
                out var diagnostics,
                TestContext.Current.CancellationToken
            );

        Assert.Empty(diagnostics);
        Assert.Empty(
            output
                .GetDiagnostics(TestContext.Current.CancellationToken)
                .Where(d => d.Severity == DiagnosticSeverity.Error)
        );
    }

    [Theory]
    [InlineData("float Speed", "CBM001", "Speed")]
    [InlineData("System.Collections.Generic.List<int> Items", "CBM001", "Items")]
    [InlineData("object Anything", "CBM001", "Anything")]
    public void A_member_that_cannot_travel_is_reported_on_its_line(string member, string id, string name)
    {
        var source = $$"""
            using CryBits.Contracts.Modules;
            [Command("mygame.bad")]
            public readonly partial record struct Bad(
                int Fine,
                {{member}});
            """;

        var result = Driver().RunGenerators(Compile(source), TestContext.Current.CancellationToken).GetRunResult();

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(id, error.Id);
        Assert.Equal(4, error.Location.GetLineSpan().StartLinePosition.Line);
        Assert.Contains(
            name,
            error.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("public record struct Plain(int A);", "CBM002")]
    [InlineData("public partial struct Hidden { private int _a; }", "CBM003")]
    public void A_type_that_cannot_be_generated_is_reported(string declaration, string id)
    {
        var source = "using CryBits.Contracts.Modules;\n[Event(\"mygame.bad\")]\n" + declaration;

        var result = Driver().RunGenerators(Compile(source), TestContext.Current.CancellationToken).GetRunResult();

        Assert.Equal(id, Assert.Single(result.Diagnostics).Id);
    }

    [Fact]
    public void Editing_an_unrelated_file_emits_nothing_again()
    {
        var token = TestContext.Current.CancellationToken;
        var compilation = Compile(Good, "class Other { }");
        var driver = Driver().RunGenerators(compilation, token);
        var edited = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees[1],
            CSharpSyntaxTree.ParseText(
                "class Other { int _x; }",
                path: compilation.SyntaxTrees[1].FilePath,
                cancellationToken: token
            )
        );

        var result = driver.RunGenerators(edited, token).GetRunResult().Results.Single();

        var reasons = result.TrackedSteps[ContractGenerator.ModelStep].SelectMany(s => s.Outputs).Select(o => o.Reason);
        Assert.All(reasons, r =>
            Assert.True(r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, r.ToString())
        );
        Assert.All(result.TrackedOutputSteps.SelectMany(s => s.Value).SelectMany(s => s.Outputs), o =>
            Assert.Equal(IncrementalStepRunReason.Cached, o.Reason)
        );
    }
}
