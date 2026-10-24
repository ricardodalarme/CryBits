using CryBits.Content.Format.Serialization;
using Grpc.AspNetCore.Server;

namespace CryBits.Content.Service.Hosting;

/// <summary>
/// The gRPC message limits of the content tooling service.
/// </summary>
/// <remarks>
/// A content bundle may legitimately exceed the gRPC 4 MiB default. The server and client use the
/// bundle format cap plus a small framing allowance so a maximum-size bundle is not rejected by
/// transport before the store can validate it.
/// </remarks>
public static class ContentGrpcLimits
{
    /// <summary>The maximum accepted message size in bytes.</summary>
    public static readonly int MaxMessageBytes = checked((int)ContentBundleFormat.MaxBundleLength + (1024 * 1024));

    /// <summary>Applies the content limits to a gRPC service collection.</summary>
    /// <param name="options">The gRPC service options.</param>
    public static void Apply(GrpcServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.MaxReceiveMessageSize = MaxMessageBytes;
        options.MaxSendMessageSize = MaxMessageBytes;
    }
}
