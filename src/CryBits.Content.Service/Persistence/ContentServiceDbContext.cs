using Microsoft.EntityFrameworkCore;

namespace CryBits.Content.Service.Persistence;

/// <summary>
/// The PostgreSQL content database of the tooling service.
/// </summary>
/// <remarks>
/// <para>
/// This database is deliberately separate from the game persistence database. It stores workspaces,
/// revisions, assets metadata, the live pointer, and the audit trail; it never stores game state and
/// the game server never opens it.
/// </para>
/// <para>
/// The context is the only EF Core surface of the content service. gRPC services depend on the
/// repositories and the workspace store, not on this type, so the storage engine can be replaced
/// without changing the protocol.
/// </para>
/// </remarks>
public sealed class ContentServiceDbContext : DbContext
{
    /// <summary>Creates the context over provider options.</summary>
    /// <param name="options">The PostgreSQL options.</param>
    public ContentServiceDbContext(DbContextOptions<ContentServiceDbContext> options)
        : base(options)
    {
    }

    /// <summary>The editable drafts.</summary>
    public DbSet<WorkspaceEntity> Workspaces => Set<WorkspaceEntity>();

    /// <summary>The revision history.</summary>
    public DbSet<RevisionEntity> Revisions => Set<RevisionEntity>();

    /// <summary>The live-revision pointer.</summary>
    public DbSet<LivePointerEntity> LivePointers => Set<LivePointerEntity>();

    /// <summary>The audit trail.</summary>
    public DbSet<AuditEntity> Audit => Set<AuditEntity>();

    /// <summary>The uploaded asset metadata.</summary>
    public DbSet<AssetEntity> Assets => Set<AssetEntity>();

    /// <summary>The asset references of each revision.</summary>
    public DbSet<RevisionAssetEntity> RevisionAssets => Set<RevisionAssetEntity>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<WorkspaceEntity>(entity =>
        {
            entity.ToTable("workspaces");
            entity.HasKey(workspace => workspace.Id);
            entity.Property(workspace => workspace.BaseRevision).IsRequired();
            entity.Property(workspace => workspace.DraftRevision).IsRequired();
            entity.Property(workspace => workspace.EditsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(workspace => workspace.AssetHashesJson).HasColumnType("jsonb").IsRequired();
            entity.Property(workspace => workspace.Version).IsConcurrencyToken().IsRequired();
            entity.Property(workspace => workspace.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(workspace => workspace.CreatedAt).IsRequired();
            entity.Property(workspace => workspace.UpdatedAt).IsRequired();
            entity.HasIndex(workspace => workspace.BaseRevision);
        });

        modelBuilder.Entity<RevisionEntity>(entity =>
        {
            entity.ToTable("revisions");
            entity.HasKey(revision => revision.Revision);
            entity.Property(revision => revision.ParentRevision);
            entity.Property(revision => revision.Status).HasConversion<int>().IsRequired();
            entity.Property(revision => revision.BundleHash).HasMaxLength(64).IsRequired();
            entity.Property(revision => revision.SchemaHash).HasMaxLength(64).IsRequired();
            entity.Property(revision => revision.ValidationReportHash).HasMaxLength(64).IsRequired();
            entity.Property(revision => revision.ReportJson).HasColumnType("text").IsRequired();
            entity.Property(revision => revision.CreatedAt).IsRequired();
            entity.Property(revision => revision.CreatedAtUnixMilliseconds).IsRequired();
            entity.HasIndex(revision => revision.CreatedAtUnixMilliseconds);
            entity.Property(revision => revision.CreatedBy).HasMaxLength(256).IsRequired();
            entity.Property(revision => revision.LiveAt);
            entity.HasIndex(revision => revision.ParentRevision);
            // Exactly one live revision at any time.
            entity.HasIndex(revision => revision.Status)
                .HasDatabaseName("ux_revisions_single_live")
                .HasFilter("\"Status\" = 2")
                .IsUnique();
        });

        modelBuilder.Entity<LivePointerEntity>(entity =>
        {
            entity.ToTable("live_pointer");
            entity.HasKey(pointer => pointer.Id);
            entity.Property(pointer => pointer.Id).ValueGeneratedNever();
            entity.Property(pointer => pointer.Revision);
            entity.Property(pointer => pointer.UpdatedAt).IsRequired();
            entity.Property(pointer => pointer.UpdatedBy).HasMaxLength(256).IsRequired();
            entity.Property(pointer => pointer.Version).IsConcurrencyToken().IsRequired();
        });

        modelBuilder.Entity<AuditEntity>(entity =>
        {
            entity.ToTable("audit");
            entity.HasKey(audit => audit.Id);
            entity.Property(audit => audit.Id).UseIdentityAlwaysColumn();
            entity.Property(audit => audit.Revision);
            entity.Property(audit => audit.Action).HasMaxLength(64).IsRequired();
            entity.Property(audit => audit.Actor).HasMaxLength(256).IsRequired();
            entity.Property(audit => audit.At).IsRequired();
            entity.Property(audit => audit.DetailJson).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(audit => audit.Revision);
            entity.HasIndex(audit => audit.At);
        });

        modelBuilder.Entity<AssetEntity>(entity =>
        {
            entity.ToTable("assets");
            entity.HasKey(asset => asset.Hash);
            entity.Property(asset => asset.Hash).HasMaxLength(64);
            entity.Property(asset => asset.Length).IsRequired();
            entity.Property(asset => asset.UploadedAt).IsRequired();
        });

        modelBuilder.Entity<RevisionAssetEntity>(entity =>
        {
            entity.ToTable("revision_assets");
            entity.HasKey(reference => new { reference.Revision, reference.AssetHash });
            entity.Property(reference => reference.AssetHash).HasMaxLength(64);
            entity.HasIndex(reference => reference.AssetHash);
        });
    }
}
