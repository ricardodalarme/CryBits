using CryBits.Content.Service.Contracts;
using Grpc.Core;
using Grpc.Core.Interceptors;

namespace CryBits.Content.Service.Hosting;

/// <summary>
/// Authenticates every content-service call from the bearer metadata.
/// </summary>
/// <remarks>
/// <para>
/// The interceptor resolves the token once and stores the principal in the call's user state. A call
/// without a valid token is rejected with <see cref="StatusCode.Unauthenticated"/> before a handler
/// runs, so a handler never has to decide whether authentication happened.
/// </para>
/// <para>
/// Authorization is per method in the handler: editing, publishing, and promotion have different role
/// requirements, and a single blanket role would let an editor promote a revision.
/// </para>
/// </remarks>
public sealed class ContentAuthInterceptor : Interceptor
{
    /// <summary>The key under which the principal is stored in the call user state.</summary>
    public const string PrincipalKey = "crybits.content.principal";

    private readonly IContentTokenDirectory _directory;
    private readonly bool _allowAnonymous;

    /// <summary>Creates the interceptor.</summary>
    /// <param name="directory">The token directory.</param>
    /// <param name="allowAnonymous">Whether anonymous calls are accepted for local tooling.</param>
    public ContentAuthInterceptor(IContentTokenDirectory directory, bool allowAnonymous)
    {
        ArgumentNullException.ThrowIfNull(directory);
        _directory = directory;
        _allowAnonymous = allowAnonymous;
    }

    /// <inheritdoc />
    public override Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        Authenticate(context);
        return continuation(request, context);
    }

    /// <inheritdoc />
    public override Task<TResponse> ClientStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        ServerCallContext context,
        ClientStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Authenticate(context);
        return continuation(requestStream, context);
    }

    /// <inheritdoc />
    public override Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Authenticate(context);
        return continuation(request, responseStream, context);
    }

    /// <inheritdoc />
    public override Task DuplexStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        DuplexStreamingServerMethod<TRequest, TResponse> continuation)
    {
        Authenticate(context);
        return continuation(requestStream, responseStream, context);
    }

    private void Authenticate(ServerCallContext context)
    {
        var authorization = context.RequestHeaders.GetValue(ContentAuthMetadata.AuthorizationKey);
        if (ContentAuthMetadata.TryReadBearer(authorization, out var token))
        {
            var principal = _directory.Resolve(token);
            if (principal is not null)
            {
                context.UserState[PrincipalKey] = principal;
                return;
            }
        }

        if (_allowAnonymous)
        {
            context.UserState[PrincipalKey] = ContentPrincipal.Anonymous;
            return;
        }

        throw ContentGrpcErrors.Create(
            ContentServiceErrorCodes.Unauthorized,
            "A valid bearer token is required for content-service calls.");
    }
}

/// <summary>
/// Resolves the authenticated principal of a call and enforces a role predicate.
/// </summary>
/// <remarks>
/// A handler that calls <see cref="Require"/> without the interceptor sees an unauthenticated failure,
/// never an implicit anonymous principal.
/// </remarks>
public static class ContentCaller
{
    /// <summary>Returns the authenticated principal of a call.</summary>
    /// <param name="context">The server call context.</param>
    /// <returns>The principal.</returns>
    public static ContentPrincipal Principal(ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.UserState.TryGetValue(ContentAuthInterceptor.PrincipalKey, out var value) &&
            value is ContentPrincipal principal
            ? principal
            : throw ContentGrpcErrors.Create(
                ContentServiceErrorCodes.Unauthorized,
                "The call has no authenticated content principal.");
    }

    /// <summary>Requires the caller to satisfy a permission predicate.</summary>
    /// <param name="context">The server call context.</param>
    /// <param name="allowed">The permission predicate.</param>
    /// <param name="message">The failure message.</param>
    /// <returns>The authenticated principal.</returns>
    public static ContentPrincipal Require(
        ServerCallContext context,
        Func<ContentPrincipal, bool> allowed,
        string message)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        var principal = Principal(context);
        if (!allowed(principal))
        {
            throw ContentGrpcErrors.Create(ContentServiceErrorCodes.Unauthorized, message);
        }

        return principal;
    }
}
