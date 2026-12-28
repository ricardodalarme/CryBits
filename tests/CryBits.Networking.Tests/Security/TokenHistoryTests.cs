using CryBits.Networking.Security;

namespace CryBits.Networking.Tests.Security;

public sealed class TokenHistoryTests
{
    private static readonly Guid AccountId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

    [Fact]
    public void First_request_becomes_the_only_pending_owner_and_retransmits_the_cached_challenge()
    {
        var history = new ConnectTokenHistory(16, 8, 60_000, serverStartUtcMs: 10_000);
        var tokenId = Guid.NewGuid();
        var salt = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var created = 0;

        var first = history.BeginOrRetransmit(
            tokenId,
            AccountId,
            80_000,
            "198.51.100.7:4000",
            salt,
            20_000,
            0,
            () =>
            {
                created++;
                return [9, 8, 7];
            },
            out var challenge1
        );

        Assert.Equal(TokenRequestAdmission.NewPending, first);
        Assert.Equal([9, 8, 7], challenge1);
        Assert.Equal(1, created);

        var again = history.BeginOrRetransmit(
            tokenId,
            AccountId,
            80_000,
            "198.51.100.7:4000",
            salt,
            20_000,
            1,
            () =>
            {
                created++;
                return [1];
            },
            out var challenge2
        );

        Assert.Equal(TokenRequestAdmission.Retransmit, again);
        Assert.Equal(challenge1, challenge2);
        Assert.Equal(1, created);

        // Another endpoint or salt never displaces or sees the pending owner's challenge.
        Assert.Equal(
            TokenRequestAdmission.Ignored,
            history.BeginOrRetransmit(
                tokenId,
                AccountId,
                80_000,
                "198.51.100.7:4001",
                salt,
                20_000,
                2,
                () => [1],
                out _
            )
        );
        Assert.Equal(
            TokenRequestAdmission.Ignored,
            history.BeginOrRetransmit(
                tokenId,
                AccountId,
                80_000,
                "198.51.100.7:4000",
                [8, 7, 6, 5, 4, 3, 2, 1],
                20_000,
                2,
                () => [1],
                out _
            )
        );
        Assert.Equal(1, created);
    }

    [Fact]
    public void Response_consumption_is_atomic_and_single_consumer()
    {
        var history = new ConnectTokenHistory(16, 8, 60_000, serverStartUtcMs: 10_000);
        var tokenId = Guid.NewGuid();
        byte[] salt = [1, 2, 3, 4, 5, 6, 7, 8];
        _ = history.BeginOrRetransmit(tokenId, AccountId, 80_000, "a:1", salt, 20_000, 0, () => [1], out _);

        Assert.Equal(TokenConsumeResult.Refused, history.TryConsume(tokenId, "b:1", salt, 20_001, 1));
        Assert.Equal(
            TokenConsumeResult.Refused,
            history.TryConsume(tokenId, "a:1", [8, 7, 6, 5, 4, 3, 2, 1], 20_001, 1)
        );
        Assert.Equal(TokenConsumeResult.Consumed, history.TryConsume(tokenId, "a:1", salt, 20_001, 1));
        Assert.Equal(TokenConsumeResult.AlreadyConsumed, history.TryConsume(tokenId, "a:1", salt, 20_001, 1));

        // After consumption, a request is refused, while the exact response stays recognizable.
        history.RememberAcceptedResponse(tokenId, [1, 2, 3]);
        Assert.True(history.IsExactAcceptedResponse(tokenId, [1, 2, 3]));
        Assert.False(history.IsExactAcceptedResponse(tokenId, [1, 2, 4]));
        Assert.Equal(
            TokenRequestAdmission.Refused,
            history.BeginOrRetransmit(tokenId, AccountId, 80_000, "a:1", salt, 20_001, 1, () => [1], out _)
        );
    }

    [Fact]
    public void Expired_token_is_refused_and_clock_rollback_cannot_extend_it()
    {
        var history = new ConnectTokenHistory(16, 8, 60_000, serverStartUtcMs: 10_000);
        var tokenId = Guid.NewGuid();
        byte[] salt = [1, 2, 3, 4, 5, 6, 7, 8];
        Assert.Equal(
            TokenRequestAdmission.NewPending,
            history.BeginOrRetransmit(tokenId, AccountId, 80_000, "a:1", salt, 70_000, 0, () => [1], out _)
        );

        // Move the wall clock past expiry, then roll it backwards: the high-water mark keeps it refused.
        history.AdvanceClock(80_001);
        Assert.Equal(
            TokenRequestAdmission.Refused,
            history.BeginOrRetransmit(tokenId, AccountId, 80_000, "a:1", salt, 10_000, 1, () => [1], out _)
        );
        Assert.Equal(TokenConsumeResult.Refused, history.TryConsume(tokenId, "a:1", salt, 10_000, 1));
        Assert.Equal(80_001, history.HighWaterUtcMs);

        // Monotonic expiry also drops the pending entry even when the wall clock is unchanged.
        var secondId = Guid.NewGuid();
        Assert.Equal(
            TokenRequestAdmission.NewPending,
            history.BeginOrRetransmit(secondId, AccountId, 120_000, "a:1", salt, 80_002, 0, () => [2], out _)
        );
        Assert.Equal(TokenConsumeResult.Refused, history.TryConsume(secondId, "a:1", salt, 80_002, 60_000));
    }

    [Fact]
    public void Expiry_beyond_the_configured_lifetime_and_before_restart_floor_are_refused()
    {
        var history = new ConnectTokenHistory(16, 8, 60_000, serverStartUtcMs: 1_000_000);
        byte[] salt = [1, 2, 3, 4, 5, 6, 7, 8];

        // Issued no more than one lifetime beyond the effective now.
        Assert.Equal(
            TokenRequestAdmission.Refused,
            history.BeginOrRetransmit(Guid.NewGuid(), AccountId, 1_070_000, "a:1", salt, 1_000_001, 0, () => [1], out _)
        );

        // Restart floor: an expiry that could have been issued before this process started is refused.
        Assert.Equal(
            TokenRequestAdmission.Refused,
            history.BeginOrRetransmit(Guid.NewGuid(), AccountId, 1_060_000, "a:1", salt, 1_000_050, 0, () => [1], out _)
        );
        Assert.Equal(
            TokenRequestAdmission.NewPending,
            history.BeginOrRetransmit(Guid.NewGuid(), AccountId, 1_060_001, "a:1", salt, 1_000_050, 0, () => [1], out _)
        );
    }

    [Fact]
    public void Full_history_refuses_without_evicting_and_per_account_cap_applies()
    {
        var history = new ConnectTokenHistory(
            capacity: 2,
            maxPendingPerAccount: 1,
            lifetimeMilliseconds: 60_000,
            serverStartUtcMs: 1_000
        );
        byte[] salt = [1, 2, 3, 4, 5, 6, 7, 8];

        Assert.Equal(
            TokenRequestAdmission.NewPending,
            history.BeginOrRetransmit(Guid.NewGuid(), AccountId, 61_500, "a:1", salt, 2_000, 0, () => [1], out _)
        );
        // Same account already has its one pending token.
        Assert.Equal(
            TokenRequestAdmission.Refused,
            history.BeginOrRetransmit(Guid.NewGuid(), AccountId, 61_500, "a:1", salt, 2_000, 0, () => [1], out _)
        );
        // A second account fills the history.
        Assert.Equal(
            TokenRequestAdmission.NewPending,
            history.BeginOrRetransmit(Guid.NewGuid(), Guid.NewGuid(), 61_500, "a:1", salt, 2_000, 0, () => [1], out _)
        );
        // History is full and unexpired entries are never evicted.
        Assert.Equal(
            TokenRequestAdmission.Refused,
            history.BeginOrRetransmit(Guid.NewGuid(), Guid.NewGuid(), 61_500, "a:1", salt, 2_000, 0, () => [1], out _)
        );
    }
}
