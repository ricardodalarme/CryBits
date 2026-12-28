using System.Text;
using CryBits.CodeGen.Contracts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace CryBits.CodeGen;

/// <summary>
/// Generates the serializer of every struct marked <c>[Command]</c>, <c>[Event]</c>, <c>[Message]</c> or
/// <c>[Component]</c> from <c>CryBits.Contracts.Modules</c> (ADR-066).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ContractGenerator : IIncrementalGenerator
{
    /// <summary>The name of the model step, for tests that check caching.</summary>
    public const string ModelStep = "CryBits.Contracts";

    private const string Command = "CryBits.Contracts.Modules.CommandAttribute";
    private const string Event = "CryBits.Contracts.Modules.EventAttribute";
    private const string Message = "CryBits.Contracts.Modules.MessageAttribute";
    private const string Component = "CryBits.Contracts.Modules.ComponentAttribute";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        Register(context, Command, ModelStep);
        Register(context, Event, ModelStep + ".Event");
        Register(context, Message, ModelStep + ".Message");
        Register(context, Component, ModelStep + ".Component");
    }

    private static void Register(IncrementalGeneratorInitializationContext context, string attribute, string step)
    {
        var models = context
            .SyntaxProvider.ForAttributeWithMetadataName(
                attribute,
                static (_, _) => true,
                (target, _) => Model((INamedTypeSymbol)target.TargetSymbol, attribute)
            )
            .Where(static model => model is not null)
            .WithTrackingName(step);

        context.RegisterSourceOutput(models, static (production, model) =>
        {
            foreach (var problem in model!.Problems)
            {
                production.ReportDiagnostic(problem.ToDiagnostic());
            }

            if (model.Source is { } source)
            {
                production.AddSource(model.HintName, SourceText.From(source, Encoding.UTF8));
            }
        });
    }

    private static ContractModel? Model(INamedTypeSymbol type, string attribute)
    {
        // A type with two of the attributes is generated once, by the first of this order.
        var first = new[] { Command, Event, Message, Component }.First(name =>
            type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == name)
        );
        return first == attribute ? ContractWriter.Build(type, partialRequired: attribute != Component) : null;
    }
}
