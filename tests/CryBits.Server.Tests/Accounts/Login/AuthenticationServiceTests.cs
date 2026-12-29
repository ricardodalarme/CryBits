using CryBits.Server.Accounts.Login;

namespace CryBits.Server.Tests.Accounts.Login;

/// <summary>Verifies credential checks, account status, and rehash-on-login.</summary>
public sealed class AuthenticationServiceTests
{
    private static readonly Argon2Parameters Fast = new(MemorySizeKb: 8, Iterations: 1, Parallelism: 1);

    [Fact]
    public async Task Valid_credentials_authenticate()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(
            passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken)
        );
        var service = Service(hasher, account);

        var result = await service.AuthenticateAsync(
            "alice",
            "secret",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(account.Id, result.Value.Account.Id);
        Assert.False(result.Value.Rehashed);
    }

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = Service(
            hasher,
            TestData.Account(passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken))
        );

        var result = await service.AuthenticateAsync(
            "alice",
            "wrong",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.InvalidCredentials, result.Error.Code);
    }

    [Fact]
    public async Task Unknown_user_uses_the_same_failure_as_a_wrong_password()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = Service(
            hasher,
            TestData.Account(passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken))
        );

        var result = await service.AuthenticateAsync(
            "nobody",
            "secret",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Equal(AuthenticationErrors.InvalidCredentials, result.Error.Code);
    }

    [Fact]
    public async Task Disabled_account_is_refused_before_character_selection()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(
            passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken),
            status: 4
        );
        var service = Service(hasher, account);

        var result = await service.AuthenticateAsync(
            "alice",
            "secret",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.AccountDisabled, result.Error.Code);
    }

    [Fact]
    public async Task Disabled_account_with_a_wrong_password_reports_invalid_credentials()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(
            passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken),
            status: 4
        );
        var service = Service(hasher, account);

        var result = await service.AuthenticateAsync(
            "alice",
            "wrong",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.InvalidCredentials, result.Error.Code);
    }

    [Fact]
    public async Task Empty_credentials_are_refused_without_a_repository_call()
    {
        var accounts = new FakeAccountRepository();
        var service = new AuthenticationService(
            new FakePersistenceStoreFactory(accounts, new FakeCharacterRepository()),
            new Argon2IdPasswordHasher(Fast)
        );

        var result = await service.AuthenticateAsync("", "", cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(AuthenticationErrors.InvalidRequest, result.Error.Code);
    }

    [Fact]
    public async Task Outdated_parameters_rehash_the_stored_hash_on_login()
    {
        var oldHasher = new Argon2IdPasswordHasher(Fast);
        var newHasher = new Argon2IdPasswordHasher(Fast with { MemorySizeKb = 16, Iterations = 2 });
        var account = TestData.Account(
            passwordHash: await oldHasher.HashAsync("secret", TestContext.Current.CancellationToken)
        );
        var repository = new FakeAccountRepository();
        repository.Accounts[account.Id] = account;
        var service = new AuthenticationService(
            new FakePersistenceStoreFactory(repository, new FakeCharacterRepository()),
            newHasher
        );

        var result = await service.AuthenticateAsync(
            "alice",
            "secret",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Rehashed);
        Assert.Equal(1, repository.UpdateCount);
        var stored = repository.Accounts[account.Id];
        Assert.True(
            (
                await newHasher.VerifyAsync(stored.PasswordHash, "secret", TestContext.Current.CancellationToken)
            ).Succeeded
        );
        Assert.False(
            (
                await newHasher.VerifyAsync(stored.PasswordHash, "secret", TestContext.Current.CancellationToken)
            ).NeedsRehash
        );
    }

    [Fact]
    public async Task Authentication_does_not_touch_the_tick_thread()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var account = TestData.Account(
            passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken)
        );
        var repository = new FakeAccountRepository();
        repository.Accounts[account.Id] = account;
        var service = new AuthenticationService(
            new FakePersistenceStoreFactory(repository, new FakeCharacterRepository()),
            hasher
        );

        await service.AuthenticateAsync("alice", "secret", cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(repository.ObservedTickThread);
    }

    [Fact]
    public async Task Parallel_wrong_passwords_lock_the_name_at_the_limit()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = Service(
            hasher,
            TestData.Account(passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken))
        );

        await Task.WhenAll(
            Enumerable
                .Range(0, AuthenticationService.MaxFailuresPerMinute * 3)
                .Select(_ =>
                    service.AuthenticateAsync(
                        "alice",
                        "wrong",
                        cancellationToken: TestContext.Current.CancellationToken
                    )
                )
        );
        var locked = await service.AuthenticateAsync(
            "alice",
            "secret",
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(locked.IsFailure);
    }

    [Fact]
    public async Task One_address_is_limited_over_all_names_and_others_are_not()
    {
        var hasher = new Argon2IdPasswordHasher(Fast);
        var service = Service(
            hasher,
            TestData.Account(passwordHash: await hasher.HashAsync("secret", TestContext.Current.CancellationToken))
        );

        for (var index = 0; index < AuthenticationService.MaxFailuresPerAddressPerMinute; index++)
        {
            await service.AuthenticateAsync($"name{index}", "wrong", "10.0.0.1", TestContext.Current.CancellationToken);
        }

        var blocked = await service.AuthenticateAsync(
            "alice",
            "secret",
            "10.0.0.1",
            TestContext.Current.CancellationToken
        );
        var other = await service.AuthenticateAsync(
            "alice",
            "secret",
            "10.0.0.2",
            TestContext.Current.CancellationToken
        );

        Assert.True(blocked.IsFailure);
        Assert.True(other.IsSuccess);
    }

    private static AuthenticationService Service(IPasswordHasher hasher, Persistence.Records.AccountRecord account)
    {
        var repository = new FakeAccountRepository();
        repository.Accounts[account.Id] = account;
        return new AuthenticationService(
            new FakePersistenceStoreFactory(repository, new FakeCharacterRepository()),
            hasher
        );
    }
}
