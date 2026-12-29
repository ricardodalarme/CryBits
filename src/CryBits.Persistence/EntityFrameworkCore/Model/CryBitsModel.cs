using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.Models;
using CryBits.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Model;

/// <summary>
/// Builds the shared durable relational model for both providers.
/// </summary>
/// <remarks>
/// <para>
/// The two providers differ only in column types (<c>jsonb</c> versus <c>TEXT</c>), so a single model
/// definition keyed by <see cref="PersistenceProvider"/> keeps the migrations honest: a column added
/// once is added for both providers.
/// </para>
/// <para>
/// The model deliberately stores no navigation from characters to their state document. The document is
/// one JSON column owned by the character row.
/// </para>
/// </remarks>
internal static class CryBitsModel
{
    /// <summary>The PostgreSQL advisory lock key used while migrating.</summary>
    internal const long MigrationLockKey = 0x43727942_4D696772; // "CryBMigr"

    /// <summary>Applies every entity configuration to the model.</summary>
    /// <param name="modelBuilder">The model being built.</param>
    /// <param name="provider">The provider that will execute the model.</param>
    public static void Configure(ModelBuilder modelBuilder, PersistenceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var types = new ColumnTypes(provider);
        ConfigureAccounts(modelBuilder, types);
        ConfigureStaffRoles(modelBuilder, types);
        ConfigureCharacters(modelBuilder, types);
        ConfigureBans(modelBuilder, types);
        ConfigureAdminAudit(modelBuilder, types);
        ConfigureContentRevisions(modelBuilder, types);
        ConfigureOutbox(modelBuilder, types);
        ConfigureItemHistory(modelBuilder, types);
        ConfigureWorldVariables(modelBuilder, types);
        ConfigureBanks(modelBuilder, types);
    }

    private static void ConfigureAccounts(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<AccountEntity>();
        entity.ToTable("accounts", table =>
        {
            table.HasCheckConstraint("ck_accounts_version", "\"Version\" >= 0");
            table.HasCheckConstraint("ck_accounts_username_normalized", "length(\"UsernameNormalized\") > 0");
        });

        entity.HasKey(account => account.Id).HasName("pk_accounts");
        entity.Property(account => account.Id).ValueGeneratedNever();
        entity.Property(account => account.UsernameNormalized).HasMaxLength(64).IsRequired();
        entity.Property(account => account.UsernameDisplay).HasMaxLength(64).IsRequired();
        entity.Property(account => account.PasswordHash).HasMaxLength(256).IsRequired();
        entity.Property(account => account.PasswordScheme).HasMaxLength(64).IsRequired();
        entity.Property(account => account.Access);
        entity.Property(account => account.Status);
        entity.Property(account => account.Version).IsConcurrencyToken();
        entity.Property(account => account.CreatedAt).HasColumnType(types.Timestamp);
        entity.Property(account => account.UpdatedAt).HasColumnType(types.Timestamp);
        entity.Property(account => account.RecoveryCodeHash).HasMaxLength(256);
        entity.Property(account => account.RecoveryCodeScheme).HasMaxLength(64);
        entity.Property(account => account.PasswordResetTokenHash).HasMaxLength(256);
        entity.Property(account => account.PasswordResetTokenScheme).HasMaxLength(64);
        entity.Property(account => account.PasswordResetTokenExpiresAt).HasColumnType(types.Timestamp);
        entity.Property(account => account.MuteExpiresAt).HasColumnType(types.Timestamp);

        entity
            .HasIndex(account => account.UsernameNormalized)
            .IsUnique()
            .HasDatabaseName("ux_accounts_username_normalized");
    }

    private static void ConfigureStaffRoles(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<StaffRoleAssignmentEntity>();
        entity.ToTable("staff_role_assignments", table =>
        {
            table.HasCheckConstraint("ck_staff_role_assignments_assigned_by", "length(\"AssignedBy\") > 0");
        });

        entity.HasKey(assignment => assignment.AccountId).HasName("pk_staff_role_assignments");
        entity.Property(assignment => assignment.AccountId).ValueGeneratedNever();
        entity.Property(assignment => assignment.RoleId);
        entity
            .Property(assignment => assignment.AssignedBy)
            .HasMaxLength(StaffRoleAssignmentRecord.MaxAssignedByLength)
            .IsRequired();
        entity.Property(assignment => assignment.AssignedAt).HasColumnType(types.Timestamp);
        entity.HasIndex(assignment => assignment.RoleId).HasDatabaseName("ix_staff_role_assignments_role_id");
        entity
            .HasOne<AccountEntity>()
            .WithOne()
            .HasForeignKey<StaffRoleAssignmentEntity>(assignment => assignment.AccountId)
            .HasConstraintName("fk_staff_role_assignments_accounts")
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureCharacters(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<CharacterEntity>();
        entity.ToTable("characters", table =>
        {
            table.HasCheckConstraint("ck_characters_version", "\"Version\" >= 0");
            table.HasCheckConstraint("ck_characters_level", "\"Level\" >= 1");
            table.HasCheckConstraint("ck_characters_name_normalized", "length(\"NameNormalized\") > 0");
        });

        entity.HasKey(character => character.Id).HasName("pk_characters");
        entity.Property(character => character.Id).ValueGeneratedNever();
        entity.Property(character => character.NameNormalized).HasMaxLength(64).IsRequired();
        entity.Property(character => character.NameDisplay).HasMaxLength(64).IsRequired();
        entity.Property(character => character.ClassId);
        entity.Property(character => character.ZoneId);
        entity.Property(character => character.MapId);
        entity.Property(character => character.WorldX);
        entity.Property(character => character.WorldY);
        entity.Property(character => character.Facing).HasMaxLength(16).IsRequired();
        entity.Property(character => character.Floor);
        entity.Property(character => character.Level);
        entity.Property(character => character.PlayedTicks);
        entity.Property(character => character.GoodsJson).HasColumnType(types.Json).IsRequired();
        entity.Property(character => character.SectionsJson).HasColumnType(types.Json).IsRequired();
        entity.Property(character => character.ContentRevision);
        entity.Property(character => character.Version).IsConcurrencyToken();
        entity.Property(character => character.CreatedAt).HasColumnType(types.Timestamp);
        entity.Property(character => character.UpdatedAt).HasColumnType(types.Timestamp);
        entity.Property(character => character.LastSeenAt).HasColumnType(types.Timestamp);

        entity
            .HasIndex(character => character.NameNormalized)
            .IsUnique()
            .HasDatabaseName("ux_characters_name_normalized");
        entity.HasIndex(character => character.AccountId).HasDatabaseName("ix_characters_account_id");

        entity
            .HasOne<AccountEntity>()
            .WithMany()
            .HasForeignKey(character => character.AccountId)
            .HasConstraintName("fk_characters_accounts")
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureBans(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<BanEntity>();
        entity.ToTable("bans", table =>
        {
            table.HasCheckConstraint("ck_bans_kind", "\"Kind\" IN (0, 1, 2)");
            table.HasCheckConstraint("ck_bans_target", "length(\"Target\") > 0");
            table.HasCheckConstraint("ck_bans_banned_by", "length(\"BannedBy\") > 0");
        });

        entity.HasKey(ban => ban.Id).HasName("pk_bans");
        entity.Property(ban => ban.Id).ValueGeneratedNever();
        entity.Property(ban => ban.Kind);
        entity.Property(ban => ban.Target).HasMaxLength(BanRecord.MaxTargetLength).IsRequired();
        entity.Property(ban => ban.Reason).HasMaxLength(BanRecord.MaxReasonLength);
        entity.Property(ban => ban.BannedBy).HasMaxLength(BanRecord.MaxTargetLength).IsRequired();
        entity.Property(ban => ban.CreatedAt).HasColumnType(types.Timestamp);
        entity.Property(ban => ban.ExpiresAt).HasColumnType(types.Timestamp);

        entity.HasIndex(ban => new { ban.Kind, ban.Target }).IsUnique().HasDatabaseName("ux_bans_kind_target");
    }

    private static void ConfigureAdminAudit(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<AdminAuditEntity>();
        entity.ToTable("admin_audit", table =>
        {
            table.HasCheckConstraint("ck_admin_audit_requester", "length(\"Requester\") > 0");
            table.HasCheckConstraint("ck_admin_audit_command", "length(\"Command\") > 0");
            table.HasCheckConstraint("ck_admin_audit_outcome", "length(\"Outcome\") > 0");
        });

        entity.HasKey(entry => entry.Id).HasName("pk_admin_audit");
        entity.Property(entry => entry.Id).ValueGeneratedNever();
        entity.Property(entry => entry.OccurredAt).HasColumnType(types.Timestamp);
        entity.Property(entry => entry.Requester).HasMaxLength(AdminAuditRecord.MaxTextLength).IsRequired();
        entity.Property(entry => entry.RequesterAccountId);
        entity.Property(entry => entry.Role);
        entity.Property(entry => entry.RoleId);
        entity.Property(entry => entry.RoleName).HasMaxLength(AdminAuditRecord.MaxTextLength).IsRequired();
        entity.Property(entry => entry.Command).HasMaxLength(AdminAuditRecord.MaxTextLength).IsRequired();
        entity.Property(entry => entry.Target).HasMaxLength(AdminAuditRecord.MaxTextLength).IsRequired();
        entity.Property(entry => entry.Outcome).HasMaxLength(AdminAuditRecord.MaxTextLength).IsRequired();
        entity.Property(entry => entry.ErrorCode).HasMaxLength(AdminAuditRecord.MaxTextLength).IsRequired();

        entity.HasIndex(entry => new { entry.OccurredAt, entry.Id }).HasDatabaseName("ix_admin_audit_occurred_at");
    }

    private static void ConfigureContentRevisions(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<ContentRevisionEntity>();
        entity.ToTable("content_revisions", table =>
        {
            table.HasCheckConstraint(
                "ck_content_revisions_status",
                "\"Status\" IN ('Draft', 'Validated', 'Published', 'Live', 'Archived')"
            );
            table.HasCheckConstraint(
                "ck_content_revisions_draft_has_no_promotion",
                "\"Status\" <> 'Draft' OR \"PromotedAt\" IS NULL"
            );
            table.HasCheckConstraint(
                "ck_content_revisions_live_has_promotion",
                "\"Status\" <> 'Live' OR \"PromotedAt\" IS NOT NULL"
            );
            table.HasCheckConstraint(
                "ck_content_revisions_parent_not_self",
                "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\""
            );
            table.HasCheckConstraint("ck_content_revisions_schema_hash", "length(\"SchemaHash\") = 64");
            table.HasCheckConstraint("ck_content_revisions_manifest_hash", "length(\"ManifestHash\") = 64");
        });

        entity.HasKey(revision => revision.Id).HasName("pk_content_revisions");
        entity.Property(revision => revision.Id).ValueGeneratedNever();
        entity.Property(revision => revision.Status).HasMaxLength(32).IsRequired();
        entity.Property(revision => revision.SchemaHash).HasMaxLength(64).IsRequired();
        entity.Property(revision => revision.ManifestHash).HasMaxLength(64).IsRequired();
        entity.Property(revision => revision.BundleUri).HasMaxLength(512).IsRequired();
        entity.Property(revision => revision.CreatedAt).HasColumnType(types.Timestamp);
        entity.Property(revision => revision.PromotedAt).HasColumnType(types.Timestamp);

        entity
            .HasOne(revision => revision.Parent)
            .WithMany()
            .HasForeignKey(revision => revision.ParentId)
            .HasConstraintName("fk_content_revisions_parent")
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(revision => revision.ParentId).HasDatabaseName("ix_content_revisions_parent_id");

        entity.HasIndex(revision => revision.Status).HasDatabaseName("ix_content_revisions_status");
        entity.HasIndex(revision => revision.CreatedAt).HasDatabaseName("ix_content_revisions_created_at");
        entity
            .HasIndex(revision => revision.Status)
            .IsUnique()
            .HasFilter("\"Status\" = 'Live'")
            .HasDatabaseName("ux_content_revisions_live");
    }

    private static void ConfigureItemHistory(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<ItemHistoryEntity>();
        entity.ToTable("item_history", table =>
        {
            table.HasCheckConstraint("ck_item_history_amount", "\"Amount\" > 0");
            table.HasCheckConstraint("ck_item_history_before", "\"Before\" >= 0");
            table.HasCheckConstraint("ck_item_history_after", "\"After\" >= 0");
            table.HasCheckConstraint("ck_item_history_tick", "\"Tick\" >= 0");
            table.HasCheckConstraint("ck_item_history_reference", "\"Reference\" >= 0");
            table.HasCheckConstraint("ck_item_history_kind", "\"Kind\" IN (0, 1, 2)");
            table.HasCheckConstraint("ck_item_history_reason", "length(\"Reason\") > 0");
        });

        entity.HasKey(row => row.Id).HasName("pk_item_history");
        entity.Property(row => row.Id).ValueGeneratedNever();
        entity.Property(row => row.Reason).HasMaxLength(ItemHistoryRecord.MaxReasonLength).IsRequired();
        entity.Property(row => row.OccurredAt).HasColumnType(types.Timestamp);
        entity.Property(row => row.TraceId);
        entity.Property(row => row.CharacterId);
        entity.Property(row => row.OtherCharacterId);
        entity.Property(row => row.ItemId);
        entity.Property(row => row.Reference);
        entity.Property(row => row.GroundKey);

        entity
            .HasIndex(row => new
            {
                row.CharacterId,
                row.Tick,
                row.Id,
            })
            .HasDatabaseName("ix_item_history_character_tick");
        entity
            .HasIndex(row => new
            {
                row.TraceId,
                row.Tick,
                row.Id,
            })
            .HasDatabaseName("ix_item_history_trace_tick");
        entity
            .HasIndex(row => new
            {
                row.ItemId,
                row.Tick,
                row.Id,
            })
            .HasDatabaseName("ix_item_history_item_tick");
        entity.HasIndex(row => new { row.Reference, row.Tick }).HasDatabaseName("ix_item_history_reference_tick");
        entity.HasIndex(row => row.OccurredAt).HasDatabaseName("ix_item_history_occurred_at");
    }

    private static void ConfigureWorldVariables(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<WorldVariableStateEntity>();
        entity.ToTable("world_variables", table =>
        {
            table.HasCheckConstraint("ck_world_variables_version", "\"Version\" >= 0");
            table.HasCheckConstraint("ck_world_variables_scope_key", "length(\"ScopeKey\") > 0");
        });

        entity.HasKey(row => row.ScopeKey).HasName("pk_world_variables");
        entity.Property(row => row.ScopeKey).HasMaxLength(64).IsRequired();
        entity.Property(row => row.StateJson).HasColumnType(types.Json).IsRequired();
        entity.Property(row => row.Version).IsRequired();
        entity.Property(row => row.UpdatedAt).HasColumnType(types.Timestamp).IsRequired();
    }

    private static void ConfigureBanks(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<BankEntity>();
        entity.ToTable("banks");
        entity.HasKey(row => new { row.Owner, row.BankId }).HasName("pk_banks");
        entity.Property(row => row.Owner).HasMaxLength(64).IsRequired();
        entity.Property(row => row.StateJson).HasColumnType(types.Json).IsRequired();
        entity.Property(row => row.UpdatedAt).HasColumnType(types.Timestamp).IsRequired();
    }

    private static void ConfigureOutbox(ModelBuilder modelBuilder, ColumnTypes types)
    {
        var entity = modelBuilder.Entity<OutboxMessageEntity>();
        entity.ToTable("outbox_messages", table =>
        {
            table.HasCheckConstraint("ck_outbox_messages_attempts", "\"Attempts\" >= 0");
            table.HasCheckConstraint("ck_outbox_messages_attempts_max", $"\"Attempts\" <= {OutboxMessage.MaxAttempts}");
        });

        entity.HasKey(message => message.Id).HasName("pk_outbox_messages");
        entity.Property(message => message.Id).ValueGeneratedNever();
        entity.Property(message => message.Type).HasMaxLength(128).IsRequired();
        entity.Property(message => message.PayloadJson).HasColumnType(types.Json).IsRequired();
        entity.Property(message => message.OccurredAt).HasColumnType(types.Timestamp);
        entity.Property(message => message.ProcessedAt).HasColumnType(types.Timestamp);
        entity.Property(message => message.NextAttemptAt).HasColumnType(types.Timestamp);
        entity.Property(message => message.LastError).HasMaxLength(2048);
        entity.Property(message => message.DeadLetteredAt).HasColumnType(types.Timestamp);

        entity
            .HasIndex(message => new
            {
                message.ProcessedAt,
                message.DeadLetteredAt,
                message.NextAttemptAt,
                message.OccurredAt,
                message.Id,
            })
            .HasDatabaseName("ix_outbox_messages_pending");
    }

    /// <summary>The provider-specific column types of the shared model.</summary>
    private readonly record struct ColumnTypes(PersistenceProvider Provider)
    {
        /// <summary>The UTC timestamp column type.</summary>
        public string Timestamp => UtcTimestamp(Provider);

        /// <summary>The opaque JSON document column type.</summary>
        public string Json => Provider == PersistenceProvider.Postgres ? "jsonb" : "TEXT";

        /// <summary>Returns the UTC timestamp column type of a provider.</summary>
        /// <param name="provider">The provider.</param>
        /// <returns><c>timestamptz</c> on PostgreSQL, integer UTC ticks on SQLite.</returns>
        public static string UtcTimestamp(PersistenceProvider provider) =>
            provider == PersistenceProvider.Postgres ? "timestamptz" : "INTEGER";
    }
}
