using System.Collections.Immutable;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>Verifies persistent bans and the administrative audit against a real SQLite file.</summary>
public sealed class SqliteBanAndAuditRepositoryTests
{
    [Fact]
    public async Task Ban_round_trips_across_a_new_store_and_normalizes_addresses()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var accountId = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
        var ban = new BanRecord(
            Guid.Parse("bbbbbbbb-0000-4000-8000-000000000001"),
            BanKind.Account,
            accountId.ToString("D"),
            "cheating",
            "account:moderator",
            TestData.Created);

        await using (var store = database.CreateStore())
        {
            var created = await store.Bans.CreateAsync(ban);
            Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

            var duplicate = await store.Bans.CreateAsync(ban);
            Assert.True(duplicate.IsFailure);
            Assert.Equal(PersistenceErrors.Duplicate, duplicate.Error.Code);
        }

        await using (var restarted = database.CreateStore())
        {
            var loaded = await restarted.Bans.GetAsync(BanKind.Account, accountId.ToString("D"));
            Assert.True(loaded.IsSuccess, loaded.IsFailure ? loaded.Error.Message : null);
            Assert.Equal(ban.Target, loaded.Value.Target);
            Assert.Equal("cheating", loaded.Value.Reason);
            Assert.Equal("account:moderator", loaded.Value.BannedBy);
            Assert.Equal(TestData.Created, loaded.Value.CreatedAt);

            var address = new BanRecord(
                Guid.NewGuid(),
                BanKind.Address,
                "127.0.0.1",
                null,
                "host",
                TestData.Updated);
            var addressStored = await restarted.Bans.CreateAsync(address);
            Assert.True(addressStored.IsSuccess, addressStored.IsFailure ? addressStored.Error.Message : null);

            var listed = await restarted.Bans.ListAsync();
            Assert.True(listed.IsSuccess);
            Assert.Equal(2, listed.Value.Length);
            Assert.Contains(listed.Value, item => item.Kind == BanKind.Address && item.Target == "127.0.0.1");
        }
    }

    [Fact]
    public async Task Ban_delete_removes_the_row_and_unknown_delete_is_not_found()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();
        var ban = new BanRecord(Guid.NewGuid(), BanKind.Character, TestData.CharacterId.ToString("D"), null, "host", TestData.Created);
        Assert.True((await store.Bans.CreateAsync(ban)).IsSuccess);

        var deleted = await store.Bans.DeleteAsync(BanKind.Character, TestData.CharacterId.ToString("D"));
        Assert.True(deleted.IsSuccess, deleted.IsFailure ? deleted.Error.Message : null);
        Assert.Equal(PersistenceErrors.NotFound, (await store.Bans.GetAsync(BanKind.Character, TestData.CharacterId.ToString("D"))).Error.Code);
        Assert.Equal(PersistenceErrors.NotFound, (await store.Bans.DeleteAsync(BanKind.Character, TestData.CharacterId.ToString("D"))).Error.Code);
    }

    [Fact]
    public async Task Admin_audit_records_and_lists_newest_first_across_stores()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var first = new AdminAuditRecord(
            Guid.Parse("cccccccc-0000-4000-8000-000000000001"),
            TestData.Created,
            "host",
            Guid.Empty,
            3,
            "ban",
            "alice",
            "succeeded",
            string.Empty);
        Guid contentRole = Guid.Parse("e31002a0-0000-4000-8000-000000000001");
        var second = new AdminAuditRecord(
            Guid.Parse("cccccccc-0000-4000-8000-000000000002"),
            TestData.Updated,
            "account:moderator",
            TestData.AccountId,
            0,
            "kick",
            "alice",
            "denied",
            "admin.unauthorized",
            contentRole,
            "role.moderator.name");

        await using (var store = database.CreateStore())
        {
            Assert.True((await store.AdminAudit.RecordAsync(first)).IsSuccess);
            Assert.True((await store.AdminAudit.RecordAsync(second)).IsSuccess);
        }

        await using (var restarted = database.CreateStore())
        {
            var listed = await restarted.AdminAudit.ListRecentAsync(10);
            Assert.True(listed.IsSuccess, listed.IsFailure ? listed.Error.Message : null);
            Assert.Equal(2, listed.Value.Length);
            Assert.Equal(second.Id, listed.Value[0].Id);
            Assert.Equal(first.Id, listed.Value[1].Id);
            Assert.Equal("admin.unauthorized", listed.Value[0].ErrorCode);
            Assert.Equal("host", listed.Value[1].Requester);
            Assert.Equal((byte)3, listed.Value[1].Role);
            Assert.Equal(Guid.Empty, listed.Value[1].RoleId);
            Assert.Equal(string.Empty, listed.Value[1].RoleName);
            Assert.Equal(contentRole, listed.Value[0].RoleId);
            Assert.Equal("role.moderator.name", listed.Value[0].RoleName);
        }
    }

    [Fact]
    public async Task Ban_and_audit_model_validation_rejects_invalid_shapes()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using var store = database.CreateStore();

        Assert.Throws<ArgumentException>(() => new BanRecord(Guid.Empty, BanKind.Account, "x", null, "host", TestData.Created));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BanRecord(Guid.NewGuid(), (BanKind)9, "x", null, "host", TestData.Created));
        Assert.Throws<ArgumentException>(() => new BanRecord(Guid.NewGuid(), BanKind.Account, " ", null, "host", TestData.Created));
        Assert.Throws<ArgumentException>(() => new BanRecord(Guid.NewGuid(), BanKind.Account, "x", new string('r', 300), "host", TestData.Created));
        Assert.Throws<ArgumentException>(() => new AdminAuditRecord(Guid.Empty, TestData.Created, "host", Guid.Empty, 0, "kick", "", "succeeded", ""));
        Assert.Throws<ArgumentException>(() => new AdminAuditRecord(Guid.NewGuid(), TestData.Created, " ", Guid.Empty, 0, "kick", "", "succeeded", ""));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new BanRecord(Guid.NewGuid(), BanKind.Account, "alice", null, "host", TestData.Created)
            {
                Kind = (BanKind)42,
            });
    }
}
