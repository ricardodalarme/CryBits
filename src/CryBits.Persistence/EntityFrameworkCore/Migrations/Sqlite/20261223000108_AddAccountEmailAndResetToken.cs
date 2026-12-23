using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class AddAccountEmailAndResetToken : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Email",
            table: "accounts",
            type: "TEXT",
            maxLength: 254,
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "PasswordResetTokenExpiresAt",
            table: "accounts",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PasswordResetTokenHash",
            table: "accounts",
            type: "TEXT",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PasswordResetTokenScheme",
            table: "accounts",
            type: "TEXT",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Email",
            table: "accounts");

        migrationBuilder.DropColumn(
            name: "PasswordResetTokenExpiresAt",
            table: "accounts");

        migrationBuilder.DropColumn(
            name: "PasswordResetTokenHash",
            table: "accounts");

        migrationBuilder.DropColumn(
            name: "PasswordResetTokenScheme",
            table: "accounts");
    }
}
