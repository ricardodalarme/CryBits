using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261223190538_AddWorldVariables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "world_variables",
            columns: table => new
            {
                ScopeKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                StateJson = table.Column<string>(type: "jsonb", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_world_variables", x => x.ScopeKey);
                table.CheckConstraint("ck_world_variables_scope_key", "length(\"ScopeKey\") > 0");
                table.CheckConstraint("ck_world_variables_version", "\"Version\" >= 0");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "world_variables");
    }
}
