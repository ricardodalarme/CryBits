using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryBits.Persistence.EntityFrameworkCore.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261228155643_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "accounts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UsernameNormalized = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                UsernameDisplay = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                PasswordHash = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                PasswordScheme = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Access = table.Column<short>(type: "INTEGER", nullable: false),
                Status = table.Column<short>(type: "INTEGER", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                RecoveryCodeHash = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                RecoveryCodeScheme = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                PasswordResetTokenHash = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                PasswordResetTokenScheme = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                PasswordResetTokenExpiresAt = table.Column<long>(type: "INTEGER", nullable: true),
                MuteExpiresAt = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accounts", x => x.Id);
                table.CheckConstraint("ck_accounts_username_normalized", "length(\"UsernameNormalized\") > 0");
                table.CheckConstraint("ck_accounts_version", "\"Version\" >= 0");
            });

        migrationBuilder.CreateTable(
            name: "admin_audit",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OccurredAt = table.Column<long>(type: "INTEGER", nullable: false),
                Requester = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                RequesterAccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                Role = table.Column<byte>(type: "INTEGER", nullable: false),
                RoleId = table.Column<Guid>(type: "TEXT", nullable: false),
                RoleName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                Command = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                Target = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                Outcome = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                ErrorCode = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_admin_audit", x => x.Id);
                table.CheckConstraint("ck_admin_audit_command", "length(\"Command\") > 0");
                table.CheckConstraint("ck_admin_audit_outcome", "length(\"Outcome\") > 0");
                table.CheckConstraint("ck_admin_audit_requester", "length(\"Requester\") > 0");
            });

        migrationBuilder.CreateTable(
            name: "banks",
            columns: table => new
            {
                Owner = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                BankId = table.Column<Guid>(type: "TEXT", nullable: false),
                StateJson = table.Column<string>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_banks", x => new { x.Owner, x.BankId });
            });

        migrationBuilder.CreateTable(
            name: "bans",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Kind = table.Column<int>(type: "INTEGER", nullable: false),
                Target = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                BannedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                ExpiresAt = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_bans", x => x.Id);
                table.CheckConstraint("ck_bans_banned_by", "length(\"BannedBy\") > 0");
                table.CheckConstraint("ck_bans_kind", "\"Kind\" IN (0, 1, 2)");
                table.CheckConstraint("ck_bans_target", "length(\"Target\") > 0");
            });

        migrationBuilder.CreateTable(
            name: "content_revisions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                ParentId = table.Column<Guid>(type: "TEXT", nullable: true),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                SchemaHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ManifestHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                BundleUri = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                CreatedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                PromotedAt = table.Column<long>(type: "INTEGER", nullable: true)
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
            name: "item_history",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TraceId = table.Column<Guid>(type: "TEXT", nullable: false),
                OccurredAt = table.Column<long>(type: "INTEGER", nullable: false),
                Tick = table.Column<long>(type: "INTEGER", nullable: false),
                Kind = table.Column<byte>(type: "INTEGER", nullable: false),
                Reason = table.Column<byte>(type: "INTEGER", nullable: false),
                IsMoney = table.Column<bool>(type: "INTEGER", nullable: false),
                CharacterId = table.Column<Guid>(type: "TEXT", nullable: false),
                OtherCharacterId = table.Column<Guid>(type: "TEXT", nullable: true),
                ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                Amount = table.Column<int>(type: "INTEGER", nullable: false),
                Before = table.Column<int>(type: "INTEGER", nullable: false),
                After = table.Column<int>(type: "INTEGER", nullable: false),
                Reference = table.Column<long>(type: "INTEGER", nullable: false),
                GroundKey = table.Column<Guid>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_item_history", x => x.Id);
                table.CheckConstraint("ck_item_history_after", "\"After\" >= 0");
                table.CheckConstraint("ck_item_history_amount", "\"Amount\" > 0");
                table.CheckConstraint("ck_item_history_before", "\"Before\" >= 0");
                table.CheckConstraint("ck_item_history_kind", "\"Kind\" IN (0, 1, 2)");
                table.CheckConstraint("ck_item_history_reason", "\"Reason\" IN (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13)");
                table.CheckConstraint("ck_item_history_reference", "\"Reference\" >= 0");
                table.CheckConstraint("ck_item_history_tick", "\"Tick\" >= 0");
            });

        migrationBuilder.CreateTable(
            name: "outbox_messages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Type = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                PayloadJson = table.Column<string>(type: "TEXT", nullable: false),
                OccurredAt = table.Column<long>(type: "INTEGER", nullable: false),
                ProcessedAt = table.Column<long>(type: "INTEGER", nullable: true),
                Attempts = table.Column<int>(type: "INTEGER", nullable: false),
                NextAttemptAt = table.Column<long>(type: "INTEGER", nullable: true),
                LastError = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                DeadLetteredAt = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_outbox_messages", x => x.Id);
                table.CheckConstraint("ck_outbox_messages_attempts", "\"Attempts\" >= 0");
                table.CheckConstraint("ck_outbox_messages_attempts_max", "\"Attempts\" <= 10");
            });

        migrationBuilder.CreateTable(
            name: "world_variables",
            columns: table => new
            {
                ScopeKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                StateJson = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_world_variables", x => x.ScopeKey);
                table.CheckConstraint("ck_world_variables_scope_key", "length(\"ScopeKey\") > 0");
                table.CheckConstraint("ck_world_variables_version", "\"Version\" >= 0");
            });

        migrationBuilder.CreateTable(
            name: "characters",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                NameNormalized = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                NameDisplay = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ClassId = table.Column<Guid>(type: "TEXT", nullable: false),
                ZoneId = table.Column<Guid>(type: "TEXT", nullable: false),
                MapId = table.Column<Guid>(type: "TEXT", nullable: false),
                WorldX = table.Column<int>(type: "INTEGER", nullable: false),
                WorldY = table.Column<int>(type: "INTEGER", nullable: false),
                Facing = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                Floor = table.Column<int>(type: "INTEGER", nullable: false),
                Level = table.Column<int>(type: "INTEGER", nullable: false),
                PlayedTicks = table.Column<long>(type: "INTEGER", nullable: false),
                GoodsJson = table.Column<string>(type: "TEXT", nullable: false),
                SectionsJson = table.Column<string>(type: "TEXT", nullable: false),
                ContentRevision = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                LastSeenAt = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_characters", x => x.Id);
                table.CheckConstraint("ck_characters_level", "\"Level\" >= 1");
                table.CheckConstraint("ck_characters_name_normalized", "length(\"NameNormalized\") > 0");
                table.CheckConstraint("ck_characters_version", "\"Version\" >= 0");
                table.ForeignKey(
                    name: "fk_characters_accounts",
                    column: x => x.AccountId,
                    principalTable: "accounts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "staff_role_assignments",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                RoleId = table.Column<Guid>(type: "TEXT", nullable: false),
                AssignedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                AssignedAt = table.Column<long>(type: "INTEGER", nullable: false)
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
            name: "ux_accounts_username_normalized",
            table: "accounts",
            column: "UsernameNormalized",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_admin_audit_occurred_at",
            table: "admin_audit",
            columns: new[] { "OccurredAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "ux_bans_kind_target",
            table: "bans",
            columns: new[] { "Kind", "Target" },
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

        migrationBuilder.CreateIndex(
            name: "ix_outbox_messages_pending",
            table: "outbox_messages",
            columns: new[] { "ProcessedAt", "DeadLetteredAt", "NextAttemptAt", "OccurredAt", "Id" });

        migrationBuilder.CreateIndex(
            name: "ix_staff_role_assignments_role_id",
            table: "staff_role_assignments",
            column: "RoleId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "admin_audit");

        migrationBuilder.DropTable(
            name: "banks");

        migrationBuilder.DropTable(
            name: "bans");

        migrationBuilder.DropTable(
            name: "characters");

        migrationBuilder.DropTable(
            name: "content_revisions");

        migrationBuilder.DropTable(
            name: "item_history");

        migrationBuilder.DropTable(
            name: "outbox_messages");

        migrationBuilder.DropTable(
            name: "staff_role_assignments");

        migrationBuilder.DropTable(
            name: "world_variables");

        migrationBuilder.DropTable(
            name: "accounts");
    }
}
