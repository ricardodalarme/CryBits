using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen.Contracts;

/// <summary>The errors of the contract generator. The codes are public; do not reuse them.</summary>
internal static class ContractDiagnostics
{
    private const string Category = "CryBits.Contracts";

    internal static readonly DiagnosticDescriptor UnsupportedMember = Create("CBM001", "Unsupported contract member");

    internal static readonly DiagnosticDescriptor NotPartial = Create("CBM002", "Contract type is not partial");

    internal static readonly DiagnosticDescriptor CannotBuild = Create("CBM003", "Contract type cannot be rebuilt");

    private static DiagnosticDescriptor Create(string id, string title) =>
        new(id, title, "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
