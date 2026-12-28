using CryBits.Networking.Security;

namespace CryBits.Networking.Abstractions;

/// <summary>The verified identity a secure session was admitted with.</summary>
/// <param name="AccountId">The account the connect token was issued for.</param>
/// <param name="CredentialVersion">The account version the token was issued against.</param>
/// <param name="TokenId">The single-use connect token identifier.</param>
/// <param name="BoundClientAddress">The canonical address the token was bound to.</param>
public readonly record struct SecureSessionClaims(
    Guid AccountId,
    long CredentialVersion,
    Guid TokenId,
    CanonicalClientAddress BoundClientAddress
)
{
    /// <summary>Never prints the token identifier or account in full.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(SecureSessionClaims);
}

/// <summary>What a client needs to present a connect token to the game listener.</summary>
/// <param name="Token">The exact connect token bytes received over TLS.</param>
/// <param name="ClientToServerRootKey">The 32-byte client-to-server root key.</param>
/// <param name="ServerToClientRootKey">The 32-byte server-to-client root key.</param>
public readonly record struct ConnectTokenCredential(
    ReadOnlyMemory<byte> Token,
    ReadOnlyMemory<byte> ClientToServerRootKey,
    ReadOnlyMemory<byte> ServerToClientRootKey
)
{
    /// <summary>Never prints the token or keys.</summary>
    /// <returns>The type name.</returns>
    public override string ToString() => nameof(ConnectTokenCredential);
}
