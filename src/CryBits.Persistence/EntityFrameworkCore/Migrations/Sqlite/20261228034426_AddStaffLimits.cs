using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261228034426_AddStaffLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "ExpiresAt",
            table: "bans",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "MuteExpiresAt",
            table: "accounts",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ExpiresAt",
            table: "bans");

        migrationBuilder.DropColumn(
            name: "MuteExpiresAt",
            table: "accounts");
    }
}
