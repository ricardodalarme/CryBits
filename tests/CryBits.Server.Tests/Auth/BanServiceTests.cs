using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Networking.Messages;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using CryBits.Server.Admin;
using CryBits.Server.Auth;
using CryBits.Server.Options;
using CryBits.Server.Persistence;

namespace CryBits.Server.Tests.Auth;

/// <summary>Verifies durable ban lookup normalization and fail-closed storage behavior.</summary>
public sealed class BanServiceTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Theory]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:bbbb::2", "2001:db8:1:2::/64")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    [InlineData("203.0.113.9", "203.0.113.9")]
    public void Address_subjects_use_the_attempt_limiter_grouping_key(string raw, string expected) =>
        Assert.Equal(expected, BanService.Normalize(BanKind.Address, raw));

    [Fact]
    public async Task Persistence_errors_fail_closed_for_every_ban_lookup()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new FailingBanPersistenceStoreFactory();
        var bans = new BanService(store);

        Assert.True(await bans.IsAddressBannedAsync("203.0.113.9", ct));
        Assert.True(await bans.IsAccountBannedAsync(TestData.AccountId, ct));
        Assert.True(await bans.IsCharacterBannedAsync(TestData.CharacterId, ct));
    }

    [Fact]
    public async Task Registration_enforces_the_address_budget_for_a_banned_address()
    {
        var ct = TestContext.Current.CancellationToken;
        var accounts = new FakeAccountRepository();
        var store = new FakePersistenceStoreFactory(
            accounts,
            new FakeCharacterRepository(),
            new FakePartyRepository());
        var bans = new BanService(store);
        var banned = await bans.BanAsync(
            BanKind.Address,
            "2001:db8:1:2:aaaa::1",
            null,
            "host",
            ct);
        Assert.True(banned.IsSuccess, banned.IsFailure ? banned.Error.Message : null);

        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = new RegistrationService(
            store,
            hasher,
            RegistrationMode.Open,
            inviteCodes: null,
            timeProvider: null,
            logger: null,
            bans: bans);

        for (var index = 0; index < RegistrationService.AttemptsPerAddressPerMinute; index++)
        {
            var refused = await service.RegisterAsync(
                $"hero{index}",
                "password-1",
                address: "2001:db8:1:2:bbbb::2",
                cancellationToken: ct);
            Assert.Equal(AccountError.RegistrationClosed, refused.Error);
        }

        var limited = await service.RegisterAsync(
            "hero_extra",
            "password-1",
            address: "2001:db8:1:2:bbbb::2",
            cancellationToken: ct);
        Assert.Equal(AccountError.TooManyAttempts, limited.Error);
    }

    private sealed class FailingBanPersistenceStoreFactory : IPersistenceStoreFactory
    {
        public Task<IPersistenceScope> OpenScopeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IPersistenceScope>(
                new CryBits.Server.Tests.FakePersistenceScope(
                    new FakeAccountRepository(),
                    new FakeCharacterRepository(),
                    new FakePartyRepository(),
                    new FailingBanRepository(),
                    new FakeAdminAuditRepository()));
    }

    private sealed class FailingBanRepository : IBanRepository
    {
        public Task<Result<BanRecord>> GetAsync(
            BanKind kind,
            string target,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<BanRecord>.Fail(PersistenceErrors.InvalidStateError("ban store down")));

        public Task<Result<BanRecord>> CreateAsync(
            BanRecord ban,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<BanRecord>.Fail(PersistenceErrors.InvalidStateError("ban store down")));

        public Task<Result> DeleteAsync(
            BanKind kind,
            string target,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Fail(PersistenceErrors.InvalidStateError("ban store down")));

        public Task<Result<ImmutableArray<BanRecord>>> ListAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<ImmutableArray<BanRecord>>.Fail(
                PersistenceErrors.InvalidStateError("ban store down")));
    }
}
