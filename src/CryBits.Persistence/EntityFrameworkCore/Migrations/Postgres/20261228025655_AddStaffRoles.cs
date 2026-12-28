using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261228025655_AddStaffRoles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "staff_role_assignments",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                AssignedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                AssignedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_staff_role_assignments", x => x.AccountId);
                table.CheckConstraint("ck_staff_role_assignments_assigned_by", "length(\"AssignedBy\") > 0");
                table.ForeignKey(
                    name: "fk_staff_role_assignments_accounts",
                    column: x => x.AccountId,
                    principalTable: "accounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_staff_role_assignments_role_id",
            table: "staff_role_assignments",
            column: "RoleId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "staff_role_assignments");
    }
}
