using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace APCS.Infrastructure.Persistence;

/// <summary>
/// Keeps application persistence contracts and custom mappings outside generated code.
/// </summary>
public partial class AppDbContext : IUnitOfWork
{
    public DbSet<InstagramIntegration> InstagramIntegrations => Set<InstagramIntegration>();

    public DbSet<InstagramIntegrationUser> InstagramIntegrationUsers => Set<InstagramIntegrationUser>();

    private bool hasSavedChanges;

    internal bool RequiresPrimaryReads => hasSavedChanges
        || ChangeTracker.HasChanges()
        || Database.CurrentTransaction is not null;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var count = base.SaveChanges(acceptAllChangesOnSuccess);
        hasSavedChanges |= count > 0;
        return count;
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        hasSavedChanges |= count > 0;
        return count;
    }

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        var transaction = await Database.BeginTransactionAsync(cancellationToken);
        return new AppDbTransaction(transaction);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        // The production provider is PostgreSQL/pgvector. The existing unit-test
        // contexts use EF Core InMemory, which cannot map Pgvector.Vector.
        if (Database.ProviderName?.Contains("InMemory", StringComparison.OrdinalIgnoreCase) == true)
            modelBuilder.Entity<RagEmbedding>().Ignore(x => x.Embedding);

        modelBuilder.Entity<AuthToken>()
            .Property<uint>("xmin")
            .IsRowVersion()
            .HasColumnName("xmin");

        modelBuilder.Entity<InstagramIntegration>(entity =>
        {
            entity.HasKey(row => row.Id).HasName("instagram_integrations_pkey");
            entity.ToTable("instagram_integrations");
            entity.HasIndex(row => row.OwnerUserId, "idx_instagram_integrations_owner")
                .HasFilter("(deleted_at IS NULL)");
            entity.HasIndex(row => new { row.OwnerUserId, row.InstagramAccountId }, "ux_instagram_integrations_user_account")
                .IsUnique()
                .HasFilter("(deleted_at IS NULL)");
            entity.HasIndex(row => row.OwnerUserId, "ux_instagram_integrations_default_owner")
                .IsUnique()
                .HasFilter("((deleted_at IS NULL) AND (is_default = true))");
            entity.Property(row => row.Id).HasDefaultValueSql("uuid_generate_v4()").HasColumnName("id");
            entity.Property(row => row.OwnerUserId).HasColumnName("owner_user_id");
            entity.Property(row => row.InstagramAccountId).HasMaxLength(255).HasColumnName("instagram_account_id");
            entity.Property(row => row.InstagramUsername).HasMaxLength(255).HasColumnName("instagram_username");
            entity.Property(row => row.PageId).HasMaxLength(255).HasColumnName("page_id");
            entity.Property(row => row.GrantedPermissions).HasColumnName("granted_permissions");
            entity.Property(row => row.Status).HasMaxLength(30).HasDefaultValue("Active").HasColumnName("status");
            entity.Property(row => row.AccessTokenEncrypted).HasColumnName("access_token_encrypted");
            entity.Property(row => row.AccessTokenLast4).HasMaxLength(4).HasColumnName("access_token_last4");
            entity.Property(row => row.AccessTokenExpiresAt).HasColumnName("access_token_expires_at");
            entity.Property(row => row.IsDefault).HasDefaultValue(false).HasColumnName("is_default");
            entity.Property(row => row.IsActive).HasDefaultValue(true).HasColumnName("is_active");
            entity.Property(row => row.LastCheckedAt).HasColumnName("last_checked_at");
            entity.Property(row => row.LastCheckSucceeded).HasColumnName("last_check_succeeded");
            entity.Property(row => row.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnName("created_at");
            entity.Property(row => row.UpdatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnName("updated_at");
            entity.Property(row => row.DeletedAt).HasColumnName("deleted_at");
            entity.HasOne(row => row.OwnerUser).WithMany()
                .HasForeignKey(row => row.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("instagram_integrations_owner_user_id_fkey");
        });

        modelBuilder.Entity<InstagramIntegrationUser>(entity =>
        {
            entity.HasKey(row => new { row.InstagramIntegrationId, row.UserId })
                .HasName("instagram_integration_users_pkey");
            entity.ToTable("instagram_integration_users");
            entity.HasIndex(row => row.UserId, "idx_instagram_integration_users_user");
            entity.Property(row => row.InstagramIntegrationId).HasColumnName("instagram_integration_id");
            entity.Property(row => row.UserId).HasColumnName("user_id");
            entity.Property(row => row.Role).HasMaxLength(30).HasDefaultValue("publisher").HasColumnName("role");
            entity.Property(row => row.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP").HasColumnName("created_at");
            entity.HasOne(row => row.InstagramIntegration).WithMany(integration => integration.Users)
                .HasForeignKey(row => row.InstagramIntegrationId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("instagram_integration_users_integration_id_fkey");
            entity.HasOne(row => row.User).WithMany()
                .HasForeignKey(row => row.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("instagram_integration_users_user_id_fkey");
        });
    }

    private sealed class AppDbTransaction(IDbContextTransaction transaction) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken = default) =>
            transaction.CommitAsync(cancellationToken);

        public Task RollbackAsync(CancellationToken cancellationToken = default) =>
            transaction.RollbackAsync(cancellationToken);

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
