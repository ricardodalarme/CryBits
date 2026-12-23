using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261223013242_AddBansAndAdminAudit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "admin_audit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OccurredAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                Requester = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                RequesterAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                Role = table.Column<byte>(type: "smallint", nullable: false),
                Command = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Target = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                Outcome = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ErrorCode = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_admin_audit", x => x.Id);
                table.CheckConstraint("ck_admin_audit_command", "length(\"Command\") > 0");
                table.CheckConstraint("ck_admin_audit_outcome", "length(\"Outcome\") > 0");
                table.CheckConstraint("ck_admin_audit_requester", "length(\"Requester\") > 0");
            });

        migrationBuilder.CreateTable(
            name: "bans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                Target = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                BannedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_bans", x => x.Id);
                table.CheckConstraint("ck_bans_banned_by", "length(\"BannedBy\") > 0");
                table.CheckConstraint("ck_bans_kind", "\"Kind\" IN (0, 1, 2)");
                table.CheckConstraint("ck_bans_target", "length(\"Target\") > 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_admin_audit_occurred_at",
            table: "admin_audit",
            columns: new[] { "OccurredAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "ux_bans_kind_target",
            table: "bans",
            columns: new[] { "Kind", "Target" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "admin_audit");

        migrationBuilder.DropTable(
            name: "bans");
    }
}
