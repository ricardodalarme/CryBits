using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261223053303_AddItemHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "item_history",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TraceId = table.Column<Guid>(type: "uuid", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                Tick = table.Column<long>(type: "bigint", nullable: false),
                Kind = table.Column<byte>(type: "smallint", nullable: false),
                Reason = table.Column<byte>(type: "smallint", nullable: false),
                IsMoney = table.Column<bool>(type: "boolean", nullable: false),
                CharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                OtherCharacterId = table.Column<Guid>(type: "uuid", nullable: true),
                ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                Amount = table.Column<int>(type: "integer", nullable: false),
                Before = table.Column<int>(type: "integer", nullable: false),
                After = table.Column<int>(type: "integer", nullable: false),
                Reference = table.Column<long>(type: "bigint", nullable: false),
                GroundKey = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_item_history", x => x.Id);
                table.CheckConstraint("ck_item_history_after", "\"After\" >= 0");
                table.CheckConstraint("ck_item_history_amount", "\"Amount\" > 0");
                table.CheckConstraint("ck_item_history_before", "\"Before\" >= 0");
                table.CheckConstraint("ck_item_history_kind", "\"Kind\" IN (0, 1, 2)");
                table.CheckConstraint("ck_item_history_reason", "\"Reason\" IN (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10)");
                table.CheckConstraint("ck_item_history_reference", "\"Reference\" >= 0");
                table.CheckConstraint("ck_item_history_tick", "\"Tick\" >= 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_item_history_character_tick",
            table: "item_history",
            columns: new[] { "CharacterId", "Tick", "Id" });

        migrationBuilder.CreateIndex(
            name: "ix_item_history_item_tick",
            table: "item_history",
            columns: new[] { "ItemId", "Tick", "Id" });

        migrationBuilder.CreateIndex(
            name: "ix_item_history_occurred_at",
            table: "item_history",
            column: "OccurredAt");

        migrationBuilder.CreateIndex(
            name: "ix_item_history_reference_tick",
            table: "item_history",
            columns: new[] { "Reference", "Tick" });

        migrationBuilder.CreateIndex(
            name: "ix_item_history_trace_tick",
            table: "item_history",
            columns: new[] { "TraceId", "Tick", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "item_history");
    }
}
