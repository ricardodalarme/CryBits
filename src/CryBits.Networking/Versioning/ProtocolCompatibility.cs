using System.Globalization;
using CryBits.Core.Hashing;
using ProtocolRejection = CryBits.Networking.Errors.ProtocolRejection;
using ProtocolErrorCode = CryBits.Networking.Errors.ProtocolErrorCode;
using ProtocolVersion = CryBits.Networking.Messages.ProtocolVersion;

namespace CryBits.Networking.Versioning;

/// <summary>
/// Compares the protocol identity of two peers and classifies the difference.
/// </summary>
/// <remarks>
/// <para>
/// The schema hash is the identity that matters. A major mismatch and a schema
/// mismatch are fatal because the wire layout differs. A minor difference is
/// allowed when the schema hash matches and the capabilities the other side
/// requires are all advertised.
/// </para>
/// <para>
/// Content revision is deliberately not part of this check: a mismatch is
/// allowed and the client downloads the server's live revision before it reports
/// <c>ZoneReady</c>.
/// </para>
/// </remarks>
public static class ProtocolCompatibility
{
    /// <summary>Compares two peers' version, schema, and capabilities.</summary>
    /// <param name="client">Protocol version the client speaks.</param>
    /// <param name="server">Protocol version the server speaks.</param>
    /// <param name="clientSchemaHash">Schema hash the client was built from.</param>
    /// <param name="serverSchemaHash">Schema hash the server was built from.</param>
    /// <param name="requiredCapabilities">Capabilities the checking side requires from the other side.</param>
    /// <param name="clientCapabilities">Capabilities the other side advertised.</param>
    /// <returns>The compatibility classification.</returns>
    public static CompatibilityResult Check(
        ProtocolVersion client,
        ProtocolVersion server,
        ContentHash clientSchemaHash,
        ContentHash serverSchemaHash,
        ulong requiredCapabilities,
        ulong clientCapabilities)
    {
        if (client.Major != server.Major)
        {
            return CompatibilityResult.MajorMismatch;
        }

        if (clientSchemaHash != serverSchemaHash)
        {
            return CompatibilityResult.SchemaMismatch;
        }

        if ((requiredCapabilities & ~clientCapabilities) != 0)
        {
            return CompatibilityResult.MissingCapability;
        }

        return CompatibilityResult.Compatible;
    }

    /// <summary>Compares the capabilities a peer advertised with the ones this side requires.</summary>
    /// <param name="requiredCapabilities">Capabilities the checking side requires.</param>
    /// <param name="advertisedCapabilities">Capabilities the peer advertised.</param>
    /// <returns><see cref="CompatibilityResult.Compatible"/> or <see cref="CompatibilityResult.MissingCapability"/>.</returns>
    public static CompatibilityResult CheckCapabilities(ulong requiredCapabilities, ulong advertisedCapabilities)
    {
        return (requiredCapabilities & ~advertisedCapabilities) != 0
            ? CompatibilityResult.MissingCapability
            : CompatibilityResult.Compatible;
    }

    /// <summary>Translates a failed comparison into a rejectable protocol error.</summary>
    /// <param name="result">Comparison result to translate.</param>
    /// <returns>
    /// A rejection whose detail explains the failure without disclosing secrets.
    /// Schema failures say explicitly that the two builds do not match.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="result"/> is <see cref="CompatibilityResult.Compatible"/>,
    /// which has no rejection.
    /// </exception>
    public static ProtocolRejection ToRejection(CompatibilityResult result)
    {
        switch (result)
        {
            case CompatibilityResult.MajorMismatch:
                return new ProtocolRejection(
                    ProtocolErrorCode.VersionMismatch,
                    "Protocol major version mismatch: the client and server builds are not compatible.");
            case CompatibilityResult.SchemaMismatch:
                return new ProtocolRejection(
                    ProtocolErrorCode.SchemaMismatch,
                    "Protocol build mismatch: the client and server were generated from different protocol schemas.");
            case CompatibilityResult.MissingCapability:
                return new ProtocolRejection(
                    ProtocolErrorCode.VersionMismatch,
                    "Protocol capability mismatch: the peer does not offer a capability this build requires.");
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(result),
                    result,
                    "A compatible comparison cannot be reported as an error.");
        }
    }

    /// <summary>Formats a missing-capability mask for diagnostics.</summary>
    /// <param name="required">Capabilities required by the checking side.</param>
    /// <param name="advertised">Capabilities the peer advertised.</param>
    /// <returns>The required bits the peer did not advertise, as invariant hexadecimal text.</returns>
    public static string FormatMissingCapabilities(ulong required, ulong advertised)
    {
        ulong missing = required & ~advertised;
        return "0x" + missing.ToString("x16", CultureInfo.InvariantCulture);
    }
}
