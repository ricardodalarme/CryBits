using System.Collections.Concurrent;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Chat;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Accounts.Login;

namespace CryBits.Server.Moderation;

/// <summary>
/// The in-memory view of account mutes that the chat system reads on the tick thread.
/// </summary>
/// <remarks>
/// <para>
/// A mute belongs to an account and is stored on it (<see cref="AccountStatusPolicy.Muted"/> and
/// <see cref="Persistence.Records.AccountRecord.MuteExpiresAt"/>), so it covers every character of the
/// account and survives a restart. The cache answers <see cref="IChatModerationQuery.IsSilenced"/> without
/// I/O, allocation, or a wall-clock read: selecting a character records which account owns it, and
/// <see cref="Admin.AdminService"/> mutes accounts off the tick.
/// </para>
/// <para>
/// A timed mute becomes a tick deadline when it is recorded off the tick, and the authoritative tick calls
/// <see cref="Advance"/> once per tick. The chat and profile systems therefore see the same answer for every
/// command of a tick, and replaying or pausing ticks changes expiry only through ticks.
/// </para>
/// </remarks>
public sealed class ModerationCache : IChatModerationQuery, ICharacterModeration
{
    private const long Permanent = long.MaxValue;

    private readonly TimeProvider _timeProvider;
    private readonly int _hertz;
    private readonly ConcurrentDictionary<Guid, Guid> _owners = new();
    private readonly ConcurrentDictionary<Guid, long> _muted = new();
    private long _currentTick;

    /// <summary>Creates the cache.</summary>
    /// <param name="timeProvider">The clock used to turn a timed mute into ticks, or <see langword="null"/> for the system clock.</param>
    /// <param name="rate">The authoritative tick rate, or <see cref="TickRate.Default"/>.</param>
    public ModerationCache(TimeProvider? timeProvider = null, TickRate? rate = null)
    {
        timeProvider ??= TimeProvider.System;
        var resolved = rate ?? TickRate.Default;
        if (resolved.Hertz == 0)
        {
            resolved = TickRate.Default;
        }

        _timeProvider = timeProvider;
        _hertz = resolved.Hertz;
    }

    /// <summary>The last tick the cache advanced to.</summary>
    public Tick CurrentTick => new(Volatile.Read(ref _currentTick));

    /// <summary>Records which account a selected character belongs to and the mute stored on it.</summary>
    /// <param name="characterId">The durable character identity.</param>
    /// <param name="accountId">The owning account.</param>
    /// <param name="storedMute">
    /// Whether the stored account is muted. <see langword="false"/> never lifts a mute, so a read that
    /// raced a new mute cannot undo it.
    /// </param>
    /// <param name="mutedUntil">When the stored mute ends, or <see langword="null"/> for a permanent mute.</param>
    public void Track(Guid characterId, Guid accountId, bool storedMute, DateTimeOffset? mutedUntil = null)
    {
        _owners[characterId] = accountId;
        if (storedMute)
        {
            MuteUntil(accountId, mutedUntil);
        }
    }

    /// <summary>Mutes one account permanently.</summary>
    /// <param name="accountId">The account.</param>
    public void Mute(Guid accountId) => MuteUntil(accountId, null);

    /// <summary>Mutes one account until a moment, or permanently when <paramref name="until"/> is absent.</summary>
    /// <param name="accountId">The account.</param>
    /// <param name="until">When the mute ends, or <see langword="null"/> for a permanent mute.</param>
    /// <remarks>
    /// This runs off the tick. The remaining wall-clock time is converted once into a tick deadline anchored
    /// at <see cref="CurrentTick"/>; every later query compares against the tick snapshot, never the clock.
    /// </remarks>
    public void MuteUntil(Guid accountId, DateTimeOffset? until)
    {
        if (accountId == Guid.Empty)
        {
            return;
        }

        if (until is null)
        {
            _muted[accountId] = Permanent;
            return;
        }

        var remaining = until.Value.ToUnixTimeMilliseconds() - _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        if (remaining <= 0)
        {
            _muted[accountId] = Volatile.Read(ref _currentTick);
            return;
        }

        long deadline;
        try
        {
            var ticks = checked(((remaining * _hertz) + 999) / 1000);
            deadline = checked(Volatile.Read(ref _currentTick) + ticks);
        }
        catch (OverflowException)
        {
            deadline = Permanent;
        }

        _muted[accountId] = deadline;
    }

    /// <summary>Removes an account's mute.</summary>
    /// <param name="accountId">The account.</param>
    /// <returns><see langword="true"/> when the account was muted.</returns>
    public bool Unmute(Guid accountId) => _muted.TryRemove(accountId, out _);

    /// <summary>Advances the tick snapshot the cache compares timed mutes against.</summary>
    /// <param name="tick">The authoritative tick that just started.</param>
    public void Advance(Tick tick)
    {
        var current = Volatile.Read(ref _currentTick);
        while (tick.Value > current)
        {
            var observed = Interlocked.CompareExchange(ref _currentTick, tick.Value, current);
            if (observed == current)
            {
                return;
            }

            current = observed;
        }
    }

    /// <summary>Returns whether an account is muted at the current tick.</summary>
    /// <param name="accountId">The account.</param>
    /// <returns><see langword="true"/> when muted and its mute has not ended.</returns>
    public bool IsMuted(Guid accountId)
    {
        if (!_muted.TryGetValue(accountId, out var deadline))
        {
            return false;
        }

        return deadline == Permanent || deadline > Volatile.Read(ref _currentTick);
    }

    /// <inheritdoc />
    public bool IsSilenced(EntityKey sender) =>
        _owners.TryGetValue(sender.Value, out var accountId) && IsMuted(accountId);
}
