using CryBits.Server.Auth;

namespace CryBits.Server.Tests.Auth;

/// <summary>Verifies credential checks, account status, and rehash-on-login.</summary>
public sealed class AuthenticationServiceTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public async Task Valid_credentials_authenticate()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(passwordHash: hasher.Hash("secret"));
        var service = Service(hasher, account);

        var result = await service.AuthenticateAsync("alice", "secret", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(account.Id, result.Value.Account.Id);
        Assert.False(result.Value.Rehashed);
    }

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = Service(hasher, TestData.Account(passwordHash: hasher.Hash("secret")));

        var result = await service.AuthenticateAsync("alice", "wrong", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.InvalidCredentials, result.Error.Code);
    }

    [Fact]
    public async Task Unknown_user_uses_the_same_failure_as_a_wrong_password()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = Service(hasher, TestData.Account(passwordHash: hasher.Hash("secret")));

        var result = await service.AuthenticateAsync("nobody", "secret", TestContext.Current.CancellationToken);

        Assert.Equal(AuthenticationErrors.InvalidCredentials, result.Error.Code);
    }

    [Fact]
    public async Task Disabled_account_is_refused_before_character_selection()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(passwordHash: hasher.Hash("secret"), status: 4);
        var service = Service(hasher, account);

        var result = await service.AuthenticateAsync("alice", "secret", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.AccountDisabled, result.Error.Code);
    }

    [Fact]
    public async Task Disabled_account_with_a_wrong_password_reports_invalid_credentials()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(passwordHash: hasher.Hash("secret"), status: 4);
        var service = Service(hasher, account);

        var result = await service.AuthenticateAsync("alice", "wrong", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.InvalidCredentials, result.Error.Code);
    }

    [Fact]
    public async Task Empty_credentials_are_refused_without_a_repository_call()
    {
        var accounts = new FakeAccountRepository();
        var service = new AuthenticationService(
            new FakePersistenceStoreFactory(accounts, new FakeCharacterRepository(), new FakePartyRepository()),
            new Argon2IdPasswordHasher(Fast));

        var result = await service.AuthenticateAsync("", "", TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.InvalidRequest, result.Error.Code);
    }

    [Fact]
    public async Task Outdated_parameters_rehash_the_stored_hash_on_login()
    {
        var oldHasher = new Argon2IdPasswordHasher(Fast);
        var newHasher = new Argon2IdPasswordHasher(Fast with { MemorySizeKb = 16, Iterations = 2 });
        var account = TestData.Account(passwordHash: oldHasher.Hash("secret"));
        var repository = new FakeAccountRepository();
        repository.Accounts[account.Id] = account;
        var service = new AuthenticationService(
            new FakePersistenceStoreFactory(repository, new FakeCharacterRepository(), new FakePartyRepository()),
            newHasher);

        var result = await service.AuthenticateAsync("alice", "secret", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Rehashed);
        Assert.Equal(1, repository.UpdateCount);
        var stored = repository.Accounts[account.Id];
        Assert.True(newHasher.Verify(stored.PasswordHash, "secret").Succeeded);
        Assert.False(newHasher.Verify(stored.PasswordHash, "secret").NeedsRehash);
    }

    [Fact]
    public async Task Authentication_does_not_touch_the_tick_thread()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(passwordHash: hasher.Hash("secret"));
        var repository = new FakeAccountRepository();
        repository.Accounts[account.Id] = account;
        var service = new AuthenticationService(
            new FakePersistenceStoreFactory(repository, new FakeCharacterRepository(), new FakePartyRepository()),
            hasher);

        await service.AuthenticateAsync("alice", "secret", TestContext.Current.CancellationToken);

        Assert.False(repository.ObservedTickThread);
    }

    private static AuthenticationService Service(IPasswordHasher hasher, CryBits.Persistence.Models.AccountRecord account)
    {
        var repository = new FakeAccountRepository();
        repository.Accounts[account.Id] = account;
        return new AuthenticationService(
            new FakePersistenceStoreFactory(repository, new FakeCharacterRepository(), new FakePartyRepository()),
            hasher);
    }
}
