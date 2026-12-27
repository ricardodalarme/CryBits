using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261227161122_GatheringItemHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history");

        migrationBuilder.AddCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history",
            sql: "\"Reason\" IN (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history");

        migrationBuilder.AddCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history",
            sql: "\"Reason\" IN (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12)");
    }
}
