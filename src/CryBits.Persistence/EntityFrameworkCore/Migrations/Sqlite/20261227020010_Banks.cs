using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261227020010_Banks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "banks",
            columns: table => new
            {
                Owner = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                BankId = table.Column<Guid>(type: "TEXT", nullable: false),
                StateJson = table.Column<string>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_banks", x => new { x.Owner, x.BankId });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "banks");
    }
}
