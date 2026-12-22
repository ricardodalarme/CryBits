using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class AddAccountRecoveryCode : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "RecoveryCodeHash",
            table: "accounts",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RecoveryCodeScheme",
            table: "accounts",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RecoveryCodeHash",
            table: "accounts");

        migrationBuilder.DropColumn(
            name: "RecoveryCodeScheme",
            table: "accounts");
    }
}
