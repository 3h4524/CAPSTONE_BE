namespace APCS.Domain.Entities;

/// <summary>A user's permission to publish through a shared Instagram connection.</summary>
public sealed class InstagramIntegrationUser
{
    public Guid InstagramIntegrationId { get; set; }

    public Guid UserId { get; set; }

    public string Role { get; set; } = "publisher";

    public DateTime CreatedAt { get; set; }

    public InstagramIntegration InstagramIntegration { get; set; } = null!;

    public User User { get; set; } = null!;
}
