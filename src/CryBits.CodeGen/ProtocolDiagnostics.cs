using Microsoft.CodeAnalysis;

namespace CryBits.CodeGen;

/// <summary>
/// The stable diagnostic descriptors emitted by the protocol wire generator. The
/// codes are part of the public contract; do not rename or reuse them.
/// </summary>
internal static class ProtocolDiagnostics
{
    private const string Category = "CryBits.Protocol";

    /// <summary>
    /// <c>CBG001</c> — a schema is syntactically or semantically invalid, or two
    /// schemas cannot be combined into one protocol.
    /// </summary>
    internal static readonly DiagnosticDescriptor InvalidSchema = Create(
        "CBG001",
        "Invalid protocol schema",
        "Protocol schema is invalid: {0}");

    /// <summary><c>CBG002</c> — a message id is declared by more than one schema.</summary>
    internal static readonly DiagnosticDescriptor DuplicateMessageId = Create(
        "CBG002",
        "Duplicate message id",
        "Message id {0} is declared more than once across the protocol schemas.");

    /// <summary><c>CBG003</c> — a message field uses a type the wire format cannot encode.</summary>
    internal static readonly DiagnosticDescriptor UnsupportedWireType = Create(
        "CBG003",
        "Unsupported wire type",
        "{0}");

    /// <summary><c>CBG004</c> — a message id is outside the wire id space.</summary>
    internal static readonly DiagnosticDescriptor MessageIdOutOfRange = Create(
        "CBG004",
        "Message id out of range",
        "Message id {0} is outside the wire id range 1..65535.");

    /// <summary>
    /// <c>CBG100</c> — a declaration kind is intentionally not emitted by this
    /// generator; a later generator owns it.
    /// </summary>
    internal static readonly DiagnosticDescriptor DeclarationNotEmitted = new DiagnosticDescriptor(
        id: "CBG100",
        title: "Declaration kind not emitted by the wire generator",
        messageFormat: "Declaration '{0}' of kind {1} is not emitted by the wire generator; {2}",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "Components, commands, and events are emitted by later protocol generators, not by the wire payload generator.");

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(
            id: id,
            title: title,
            messageFormat: message,
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: null);
    }
}
