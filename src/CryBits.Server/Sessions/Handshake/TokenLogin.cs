using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Handshake;
using CryBits.Networking.Messages;
using CryBits.Server.Accounts;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Saving;

namespace CryBits.Server.Sessions.Handshake;

/// <summary>Authenticates a verified connect token and builds the first two handshake messages.</summary>
internal sealed class TokenLogin
{
    private readonly ISessionBans? _bans;
    private readonly IPersistenceStoreFactory? _stores;
    private readonly ICharacterService _characters;
    private readonly string? _remoteAddress;
    private readonly SecureSessionClaims? _secureClaims;

    /// <summary>Creates the token login step.</summary>
    public TokenLogin(
        ISessionBans? bans,
        IPersistenceStoreFactory? stores,
        ICharacterService characters,
        string? remoteAddress,
        SecureSessionClaims? secureClaims
    )
    {
        _bans = bans;
        _stores = stores;
        _characters = characters;
        _remoteAddress = remoteAddress;
        _secureClaims = secureClaims;
    }

    /// <summary>Accepts the client hello and answers with the token identity.</summary>
    public async ValueTask<SessionHandshakeOutcome> AcceptAsync(
        ClientHello hello,
        HandshakeState state,
        CancellationToken cancellationToken
    )
    {
        if (_secureClaims is not { } claims)
        {
            return HandshakeOutcomes.Reject(
                ProtocolErrorCode.InvalidState,
                "A game connection needs a connect token. Sign in at the TLS login endpoint."
            );
        }

        var now = state.Clock.NowMilliseconds;
        if (state.Handshake.State == ServerHandshakeState.AwaitingClientHello)
        {
            state.RefreshContent();
        }

        var step = state.Handshake.AcceptClientHello(
            in hello,
            now,
            state.NextDeadline(now, ServerHandshakeState.AwaitingAuthResult)
        );
        if (step.Action == HandshakeAction.Reject)
        {
            return new SessionHandshakeOutcome.Reject(step.Error!.Value);
        }

        if (step.Action == HandshakeAction.Terminated)
        {
            return new SessionHandshakeOutcome.Terminate(SessionCloseReason.PeerProtocolError);
        }

        if (step.Action != HandshakeAction.SendServerHello)
        {
            return HandshakeOutcomes.Reject(
                ProtocolErrorCode.Internal,
                "The handshake machine did not answer the client hello."
            );
        }

        return await AuthenticateTokenClaimsAsync(state.Handshake.CreateServerHello(), claims, state, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<SessionHandshakeOutcome> AuthenticateTokenClaimsAsync(
        ServerHello serverHello,
        SecureSessionClaims claims,
        HandshakeState state,
        CancellationToken cancellationToken
    )
    {
        var now = state.Clock.NowMilliseconds;
        byte accessLevel = 0;

        if (_stores is not null)
        {
            await using var scope = await _stores.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var found = await scope.Accounts.GetAsync(claims.AccountId, cancellationToken).ConfigureAwait(false);
            if (
                found.IsFailure
                || found.Value.Version != claims.CredentialVersion
                || !AccountStatusPolicy.IsActive(found.Value.Status)
            )
            {
                return await RefuseTokenAuthenticationAsync(serverHello, state).ConfigureAwait(false);
            }

            accessLevel = found.Value.Access <= 0 ? (byte)0 : (byte)Math.Min(found.Value.Access, byte.MaxValue);
        }

        if (
            _bans is not null
            && (
                await _bans.IsAccountBannedAsync(claims.AccountId, cancellationToken).ConfigureAwait(false)
                || (
                    _remoteAddress is not null
                    && await _bans.IsAddressBannedAsync(_remoteAddress, cancellationToken).ConfigureAwait(false)
                )
            )
        )
        {
            return await RefuseTokenAuthenticationAsync(serverHello, state).ConfigureAwait(false);
        }

        var listed = await _characters.ListAsync(claims.AccountId, cancellationToken).ConfigureAwait(false);
        if (listed.IsFailure)
        {
            return await RefuseTokenAuthenticationAsync(serverHello, state).ConfigureAwait(false);
        }

        var summaries = CharacterListSnapshot
            .Of(listed.Value, state.PinnedContent ?? state.Content.Snapshot, AccountError.None)
            .Summaries;
        var result = new AuthResult(claims.AccountId, summaries, 0);
        var submitted = state.Handshake.SubmitAuthResult(
            in result,
            now,
            state.NextDeadline(now, ServerHandshakeState.AwaitingSelectCharacter)
        );
        if (submitted.Action == HandshakeAction.Reject)
        {
            return new SessionHandshakeOutcome.Reject(submitted.Error!.Value);
        }

        if (submitted.Action != HandshakeAction.SendAuthResult)
        {
            return HandshakeOutcomes.Reject(
                ProtocolErrorCode.Internal,
                "The handshake machine did not accept the token identity."
            );
        }

        state.AccountId = claims.AccountId;
        state.AccessLevel = accessLevel;
        return new SessionHandshakeOutcome.ServerHelloThenAuthResult(
            serverHello,
            result,
            claims.AccountId,
            claims.CredentialVersion,
            accessLevel,
            CloseAfterSend: false,
            SessionCloseReason.None
        );
    }

    private static ValueTask<SessionHandshakeOutcome> RefuseTokenAuthenticationAsync(
        ServerHello serverHello,
        HandshakeState state
    )
    {
        var refused = new AuthResult(
            Guid.Empty,
            CharacterListSnapshot.Empty(AccountError.InvalidCredentials).Summaries,
            (ushort)AccountError.InvalidCredentials
        );
        var now = state.Clock.NowMilliseconds;
        var submitted = state.Handshake.SubmitAuthResult(
            in refused,
            now,
            state.NextDeadline(now, ServerHandshakeState.AwaitingSelectCharacter)
        );
        if (submitted.Action == HandshakeAction.Reject)
        {
            return new ValueTask<SessionHandshakeOutcome>(new SessionHandshakeOutcome.Reject(submitted.Error!.Value));
        }

        return new ValueTask<SessionHandshakeOutcome>(
            new SessionHandshakeOutcome.ServerHelloThenAuthResult(
                serverHello,
                refused,
                Guid.Empty,
                -1,
                0,
                CloseAfterSend: true,
                SessionCloseReason.AuthenticationRejected
            )
        );
    }
}
