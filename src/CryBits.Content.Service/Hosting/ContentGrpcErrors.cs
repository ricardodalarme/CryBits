using CryBits.Content.Service.Contracts;
using CryBits.Core.Results;
using Grpc.Core;

namespace CryBits.Content.Service.Hosting;

/// <summary>
/// Maps stable content errors to gRPC status codes and trailers.
/// </summary>
/// <remarks>
/// The status code is coarse and conventional; the stable machine-readable reason travels in the
/// <c>content-error-code</c> trailer and at the start of the status detail. Clients must switch on the
/// trailer, never on the human-readable message.
/// </remarks>
public static class ContentGrpcErrors
{
    /// <summary>Creates an RPC exception for a stable error.</summary>
    /// <param name="error">The content error.</param>
    /// <returns>The exception to throw from a handler.</returns>
    public static RpcException From(Error error) => Create(error.Code, error.Message);

    /// <summary>Creates an RPC exception for a stable code and message.</summary>
    /// <param name="code">The stable content error code.</param>
    /// <param name="message">The human-readable message.</param>
    /// <returns>The exception to throw from a handler.</returns>
    public static RpcException Create(string code, string message)
    {
        var status = new Status(StatusCodeFor(code), FormattableString.Invariant($"{code}: {message}"));
        var trailers = new Metadata
        {
            { ContentAuthMetadata.ErrorCodeKey, code },
        };
        return new RpcException(status, trailers);
    }

    /// <summary>Maps a stable code to a gRPC status code.</summary>
    /// <param name="code">The content error code.</param>
    /// <returns>The status code.</returns>
    public static StatusCode StatusCodeFor(string code) =>
        code switch
        {
            ContentServiceErrorCodes.NotFound => StatusCode.NotFound,
            ContentServiceErrorCodes.Conflict => StatusCode.Aborted,
            ContentServiceErrorCodes.ValidationFailed => StatusCode.FailedPrecondition,
            ContentServiceErrorCodes.Unauthorized => StatusCode.Unauthenticated,
            ContentServiceErrorCodes.HashMismatch => StatusCode.InvalidArgument,
            ContentServiceErrorCodes.Unavailable => StatusCode.Unavailable,
            ContentServiceErrorCodes.InvalidArgument => StatusCode.InvalidArgument,
            _ => StatusCode.Unknown,
        };
}
