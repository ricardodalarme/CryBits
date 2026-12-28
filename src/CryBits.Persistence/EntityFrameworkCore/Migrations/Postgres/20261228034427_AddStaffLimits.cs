using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261228034427_AddStaffLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ExpiresAt",
            table: "bans",
            type: "timestamptz",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "MuteExpiresAt",
            table: "accounts",
            type: "timestamptz",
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
