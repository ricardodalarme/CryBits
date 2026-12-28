using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261228044656_AddStaffAuditRole : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "RoleId",
            table: "admin_audit",
            type: "TEXT",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<string>(
            name: "RoleName",
            table: "admin_audit",
            type: "TEXT",
            maxLength: 256,
            nullable: false,
            defaultValue: "");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RoleId",
            table: "admin_audit");

        migrationBuilder.DropColumn(
            name: "RoleName",
            table: "admin_audit");
    }
}
