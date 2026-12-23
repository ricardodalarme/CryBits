using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class AddAccountEmailAndResetToken : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Email",
            table: "accounts",
            type: "character varying(254)",
            maxLength: 254,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "PasswordResetTokenExpiresAt",
            table: "accounts",
            type: "timestamptz",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PasswordResetTokenHash",
            table: "accounts",
            type: "character varying(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PasswordResetTokenScheme",
            table: "accounts",
            type: "character varying(64)",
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
