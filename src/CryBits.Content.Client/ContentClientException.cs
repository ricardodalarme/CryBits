using CryBits.Content.Service.Contracts;
using Grpc.Core;

namespace CryBits.Content.Client;

/// <summary>
/// A content-service call failure with its stable content error code.
/// </summary>
/// <remarks>
/// The code is read from the <c>content-error-code</c> trailer when present and otherwise derived from
/// the gRPC status. Callers switch on <see cref="ErrorCode"/>, never on the message.
/// </remarks>
public sealed class ContentClientException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="errorCode">The stable content error code.</param>
    /// <param name="statusCode">The gRPC status code.</param>
    /// <param name="message">The human-readable detail.</param>
    /// <param name="innerException">The underlying RPC exception.</param>
    public ContentClientException(
        string errorCode,
        StatusCode statusCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
    }

    /// <summary>The stable content error code.</summary>
    public string ErrorCode { get; }

    /// <summary>The gRPC status code.</summary>
    public StatusCode StatusCode { get; }

    /// <summary>Maps an RPC exception to the stable error.</summary>
    /// <param name="exception">The RPC failure.</param>
    /// <returns>The mapped exception.</returns>
    public static ContentClientException From(RpcException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var code = exception.Trailers.GetValue(ContentAuthMetadata.ErrorCodeKey);
        if (string.IsNullOrEmpty(code))
        {
            code = exception.StatusCode switch
            {
                StatusCode.NotFound => ContentServiceErrorCodes.NotFound,
                StatusCode.Aborted or StatusCode.FailedPrecondition => ContentServiceErrorCodes.Conflict,
                StatusCode.Unauthenticated or StatusCode.PermissionDenied => ContentServiceErrorCodes.Unauthorized,
                StatusCode.InvalidArgument => ContentServiceErrorCodes.InvalidArgument,
                StatusCode.Unavailable or StatusCode.DeadlineExceeded => ContentServiceErrorCodes.Unavailable,
                _ => ContentServiceErrorCodes.Unavailable,
            };
        }

        return new ContentClientException(code, exception.StatusCode, exception.Status.Detail, exception);
    }
}
