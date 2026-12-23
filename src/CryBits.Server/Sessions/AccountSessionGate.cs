using System.Collections.Concurrent;

namespace CryBits.Server.Sessions;

/// <summary>
/// Serializes session identity publication against account credential changes.
/// </summary>
/// <remarks>
/// <para>
/// A login reads the account at some optimistic <see cref="CryBits.Persistence.Models.AccountRecord.Version"/>
/// before it publishes the session identity. A credential change commits a newer version and terminates the
/// account's sessions. Both operations take the same per-account gate, so a login is either terminated by the
/// change or refused because the change superseded the version it authenticated against; a session cannot
/// slip between the two.
/// </para>
/// <para>
/// The gate holds no session state: the caller supplies the publish and terminate actions. Both callbacks run
/// under the per-account lock and must be non-blocking.
/// </para>
/// </remarks>
public sealed class AccountSessionGate
{
    private readonly ConcurrentDictionary<Guid, AccountState> _accounts = new();

    /// <summary>
    /// Publishes a session identity unless a credential change at a newer version already superseded it.
    /// </summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="credentialVersion">The account version the login authenticated against.</param>
    /// <param name="publish">The non-blocking action that records the identity on the session.</param>
    /// <returns>
    /// <see langword="true"/> when the identity was published; <see langword="false"/> when a credential
    /// change at a newer version superseded the login.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="publish"/> is <see langword="null"/>.</exception>
    public bool TryEstablish(Guid accountId, long credentialVersion, Action publish)
    {
        ArgumentNullException.ThrowIfNull(publish);

        if (accountId == Guid.Empty)
        {
            publish();
            return true;
        }

        var state = _accounts.GetOrAdd(accountId, static _ => new AccountState());
        lock (state.Sync)
        {
            if (credentialVersion < state.TerminatedVersion)
            {
                return false;
            }

            publish();
            return true;
        }
    }

    /// <summary>
    /// Records a credential change and terminates the account's older sessions atomically.
    /// </summary>
    /// <param name="accountId">The account whose credentials changed.</param>
    /// <param name="credentialVersion">The account version after the change.</param>
    /// <param name="terminate">The non-blocking action that aborts the matching sessions.</param>
    /// <exception cref="ArgumentNullException"><paramref name="terminate"/> is <see langword="null"/>.</exception>
    public void Terminate(Guid accountId, long credentialVersion, Action terminate)
    {
        ArgumentNullException.ThrowIfNull(terminate);

        if (accountId == Guid.Empty)
        {
            terminate();
            return;
        }

        var state = _accounts.GetOrAdd(accountId, static _ => new AccountState());
        lock (state.Sync)
        {
            if (credentialVersion > state.TerminatedVersion)
            {
                state.TerminatedVersion = credentialVersion;
            }

            terminate();
        }
    }

    private sealed class AccountState
    {
        public object Sync { get; } = new();

        public long TerminatedVersion { get; set; } = -1;
    }
}
