using CryBits.Persistence.Records;
#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

using CryBits.Persistence.Tests.Models;

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>Verifies the staff role assignment repository and its migration on SQLite.</summary>
public sealed class SqliteStaffRoleRepositoryTests
{
    private static readonly Guid RoleA = Guid.Parse("e31002a0-0000-4000-8000-000000000001");
    private static readonly Guid RoleB = Guid.Parse("e31002a0-0000-4000-8000-000000000002");

    [Fact]
    public async Task The_migration_adds_the_assignment_table_and_assign_revoke_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var account = TestData.Account(
            usernameNormalized: "holder",
            id: Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000a1")
        );
        await database.SeedAsync(account);

        await using (var store = database.CreateStore())
        {
            var missing = await store.StaffRoles.GetAsync(account.Id);
            Assert.True(missing.IsFailure);
            Assert.Equal(PersistenceErrors.NotFound, missing.Error.Code);

            var assigned = await store.StaffRoles.AssignAsync(
                new StaffRoleAssignmentRecord(account.Id, RoleA, "host", TestData.Created)
            );
            Assert.True(assigned.IsSuccess, assigned.IsFailure ? assigned.Error.Message : null);
        }

        // A new process boundary reads the same durable assignment.
        await using (var restarted = database.CreateStore())
        {
            var read = await restarted.StaffRoles.GetAsync(account.Id);
            Assert.True(read.IsSuccess, read.IsFailure ? read.Error.Message : null);
            Assert.Equal(RoleA, read.Value.RoleId);
            Assert.Equal("host", read.Value.AssignedBy);

            var replaced = await restarted.StaffRoles.AssignAsync(
                new StaffRoleAssignmentRecord(account.Id, RoleB, "owner", TestData.Created.AddMinutes(1))
            );
            Assert.True(replaced.IsSuccess, replaced.IsFailure ? replaced.Error.Message : null);
            Assert.Equal(RoleB, (await restarted.StaffRoles.GetAsync(account.Id)).Value.RoleId);
            Assert.Single((await restarted.StaffRoles.ListAsync()).Value);
        }

        await using (var store = database.CreateStore())
        {
            Assert.True((await store.StaffRoles.RevokeAsync(account.Id)).IsSuccess);
            Assert.True((await store.StaffRoles.RevokeAsync(account.Id)).IsFailure);
            Assert.Empty((await store.StaffRoles.ListAsync()).Value);
        }
    }

    [Fact]
    public async Task Deleting_an_account_removes_its_role_assignment()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var account = TestData.Account(
            usernameNormalized: "deleted",
            id: Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000a2")
        );
        await database.SeedAsync(account);

        await using (var store = database.CreateStore())
        {
            Assert.True(
                (
                    await store.StaffRoles.AssignAsync(
                        new StaffRoleAssignmentRecord(account.Id, RoleA, "host", TestData.Created)
                    )
                ).IsSuccess
            );
            var deleted = await store.Accounts.DeleteAsync(account.Id, 0);
            Assert.True(deleted.IsSuccess, deleted.IsFailure ? deleted.Error.Message : null);
        }

        await using var verify = database.CreateStore();
        Assert.Empty((await verify.StaffRoles.ListAsync()).Value);
    }
}
