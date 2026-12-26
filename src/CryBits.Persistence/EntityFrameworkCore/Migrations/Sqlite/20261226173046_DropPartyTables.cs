using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261226173046_DropPartyTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "party_members");

        migrationBuilder.DropTable(
            name: "parties");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "parties",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                LeaderCharacterId = table.Column<Guid>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_parties", x => x.Id);
                table.CheckConstraint("ck_parties_version", "\"Version\" >= 0");
                table.ForeignKey(
                    name: "fk_parties_leader_character",
                    column: x => x.LeaderCharacterId,
                    principalTable: "characters",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "party_members",
            columns: table => new
            {
                PartyId = table.Column<Guid>(type: "TEXT", nullable: false),
                CharacterId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_party_members", x => new { x.PartyId, x.CharacterId });
                table.ForeignKey(
                    name: "fk_party_members_characters",
                    column: x => x.CharacterId,
                    principalTable: "characters",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_party_members_parties",
                    column: x => x.PartyId,
                    principalTable: "parties",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_parties_leader_character_id",
            table: "parties",
            column: "LeaderCharacterId");

        migrationBuilder.CreateIndex(
            name: "ix_party_members_party_id",
            table: "party_members",
            column: "PartyId");

        migrationBuilder.CreateIndex(
            name: "ux_party_members_character_id",
            table: "party_members",
            column: "CharacterId",
            unique: true);
    }
}
