namespace APCS.Domain.Entities;

/// <summary>A per-user Instagram Professional account connection.</summary>
public sealed class InstagramIntegration
{
    public Guid Id { get; set; }

    /// <summary>The application user that authorized this connection.</summary>
    public Guid OwnerUserId { get; set; }

    public string InstagramAccountId { get; set; } = null!;

    public string? InstagramUsername { get; set; }

    public string? PageId { get; set; }

    public string? GrantedPermissions { get; set; }

    public string Status { get; set; } = "Active";

    public string AccessTokenEncrypted { get; set; } = null!;

    public string? AccessTokenLast4 { get; set; }

    public DateTime? AccessTokenExpiresAt { get; set; }

    public bool IsDefault { get; set; }

    public bool IsActive { get; set; }

    public DateTime? LastCheckedAt { get; set; }

    public bool? LastCheckSucceeded { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public User OwnerUser { get; set; } = null!;

    public ICollection<InstagramIntegrationUser> Users { get; set; } = new List<InstagramIntegrationUser>();
}
