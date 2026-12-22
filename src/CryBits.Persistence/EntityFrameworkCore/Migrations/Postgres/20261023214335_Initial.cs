using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UsernameNormalized = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UsernameDisplay = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PasswordScheme = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Access = table.Column<short>(type: "smallint", nullable: false),
                    Status = table.Column<short>(type: "smallint", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.Id);
                    table.CheckConstraint("ck_accounts_username_normalized", "length(\"UsernameNormalized\") > 0");
                    table.CheckConstraint("ck_accounts_version", "\"Version\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "content_revisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SchemaHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ManifestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BundleUri = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    PromotedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_content_revisions", x => x.Id);
                    table.CheckConstraint("ck_content_revisions_draft_has_no_promotion", "\"Status\" <> 'Draft' OR \"PromotedAt\" IS NULL");
                    table.CheckConstraint("ck_content_revisions_live_has_promotion", "\"Status\" <> 'Live' OR \"PromotedAt\" IS NOT NULL");
                    table.CheckConstraint("ck_content_revisions_manifest_hash", "length(\"ManifestHash\") = 64");
                    table.CheckConstraint("ck_content_revisions_parent_not_self", "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\"");
                    table.CheckConstraint("ck_content_revisions_schema_hash", "length(\"SchemaHash\") = 64");
                    table.CheckConstraint("ck_content_revisions_status", "\"Status\" IN ('Draft', 'Validated', 'Published', 'Live', 'Archived')");
                    table.ForeignKey(
                        name: "fk_content_revisions_parent",
                        column: x => x.ParentId,
                        principalTable: "content_revisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    LastError = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    DeadLetteredAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.Id);
                    table.CheckConstraint("ck_outbox_messages_attempts", "\"Attempts\" >= 0");
                    table.CheckConstraint("ck_outbox_messages_attempts_max", "\"Attempts\" <= 10");
                });

            migrationBuilder.CreateTable(
                name: "characters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    NameNormalized = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NameDisplay = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClassId = table.Column<Guid>(type: "uuid", nullable: false),
                    StateJson = table.Column<string>(type: "jsonb", nullable: false),
                    StateSchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    ContentRevision = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_characters", x => x.Id);
                    table.CheckConstraint("ck_characters_name_normalized", "length(\"NameNormalized\") > 0");
                    table.CheckConstraint("ck_characters_state_schema_version", "\"StateSchemaVersion\" >= 1");
                    table.CheckConstraint("ck_characters_version", "\"Version\" >= 0");
                    table.ForeignKey(
                        name: "fk_characters_accounts",
                        column: x => x.AccountId,
                        principalTable: "accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "parties",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LeaderCharacterId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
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
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    CharacterId = table.Column<Guid>(type: "uuid", nullable: false)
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
                name: "ux_accounts_username_normalized",
                table: "accounts",
                column: "UsernameNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_characters_account_id",
                table: "characters",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "ux_characters_name_normalized",
                table: "characters",
                column: "NameNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_content_revisions_created_at",
                table: "content_revisions",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "ix_content_revisions_parent_id",
                table: "content_revisions",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "ux_content_revisions_live",
                table: "content_revisions",
                column: "Status",
                unique: true,
                filter: "\"Status\" = 'Live'");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_pending",
                table: "outbox_messages",
                columns: new[] { "ProcessedAt", "DeadLetteredAt", "NextAttemptAt", "OccurredAt", "Id" });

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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_revisions");

            migrationBuilder.DropTable(
                name: "outbox_messages");

            migrationBuilder.DropTable(
                name: "party_members");

            migrationBuilder.DropTable(
                name: "parties");

            migrationBuilder.DropTable(
                name: "characters");

            migrationBuilder.DropTable(
                name: "accounts");
        }
    }
}
