using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261228190152_ItemHistoryReasonText : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history");

        migrationBuilder.AlterColumn<string>(
            name: "Reason",
            table: "item_history",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            oldClrType: typeof(byte),
            oldType: "smallint");

        migrationBuilder.Sql(
            """
            UPDATE "item_history"
            SET "Reason" = CASE CAST("Reason" AS INTEGER)
                WHEN 0 THEN 'kill'
                WHEN 1 THEN 'loot'
                WHEN 2 THEN 'shop'
                WHEN 3 THEN 'trade'
                WHEN 4 THEN 'quest'
                WHEN 5 THEN 'admin'
                WHEN 6 THEN 'drop'
                WHEN 7 THEN 'pickup'
                WHEN 8 THEN 'use'
                WHEN 9 THEN 'repair'
                WHEN 10 THEN 'other'
                WHEN 11 THEN 'bank'
                WHEN 12 THEN 'crafting'
                WHEN 13 THEN 'gathering'
                ELSE 'other'
            END;
            """
        );

        migrationBuilder.AddCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history",
            sql: "length(\"Reason\") > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history");

        migrationBuilder.Sql(
            """
            UPDATE "item_history"
            SET "Reason" = CASE "Reason"
                WHEN 'kill' THEN '0'
                WHEN 'loot' THEN '1'
                WHEN 'shop' THEN '2'
                WHEN 'trade' THEN '3'
                WHEN 'quest' THEN '4'
                WHEN 'admin' THEN '5'
                WHEN 'drop' THEN '6'
                WHEN 'pickup' THEN '7'
                WHEN 'use' THEN '8'
                WHEN 'repair' THEN '9'
                WHEN 'bank' THEN '11'
                WHEN 'crafting' THEN '12'
                WHEN 'gathering' THEN '13'
                ELSE '10'
            END;
            """
        );

        migrationBuilder.AlterColumn<byte>(
            name: "Reason",
            table: "item_history",
            type: "smallint",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(64)",
            oldMaxLength: 64);

        migrationBuilder.AddCheckConstraint(
            name: "ck_item_history_reason",
            table: "item_history",
            sql: "\"Reason\" IN (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13)");
    }
}
