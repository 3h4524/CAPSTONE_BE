using System;
using System.Collections.Generic;

namespace APCS.Domain.Entities;

public partial class User
{
    public Guid Id { get; set; }

    public string Email { get; set; } = null!;

    public string? PasswordHash { get; set; }

    public string FullName { get; set; } = null!;

    public string? OauthGoogleId { get; set; }

    public string? OauthProvider { get; set; }

    public string? AvatarUrl { get; set; }

    public string AccountStatus { get; set; } = null!;

    public bool? EmailVerified { get; set; }

    public DateTime? EmailVerifiedAt { get; set; }

    public DateTime? LastLoginAt { get; set; }

    public DateTime? CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public DateTime? Birthday { get; set; }

    public DateTime? SuspendedUntil { get; set; }

    public virtual ICollection<ApiKey> ApiKeys { get; set; } = new List<ApiKey>();

    public virtual ICollection<ApiUsageRecord> ApiUsageRecords { get; set; } = new List<ApiUsageRecord>();

    public virtual ICollection<AssistantConversation> AssistantConversations { get; set; } = new List<AssistantConversation>();

    public virtual ICollection<AssistantPendingAction> AssistantPendingActions { get; set; } = new List<AssistantPendingAction>();

    public virtual ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();

    public virtual ICollection<AuthToken> AuthTokens { get; set; } = new List<AuthToken>();

    public virtual ICollection<BatchJob> BatchJobs { get; set; } = new List<BatchJob>();

    public virtual ICollection<Batch> Batches { get; set; } = new List<Batch>();

    public virtual ICollection<DesignTemplate> DesignTemplates { get; set; } = new List<DesignTemplate>();

    public virtual ICollection<EtsyIntegration> EtsyIntegrations { get; set; } = new List<EtsyIntegration>();

    public virtual ICollection<ExportPackage> ExportPackages { get; set; } = new List<ExportPackage>();

    public virtual ICollection<Feature> Features { get; set; } = new List<Feature>();

    public virtual ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();

    public virtual ICollection<MediaJob> MediaJobs { get; set; } = new List<MediaJob>();

    public virtual ICollection<MockupImage> MockupImages { get; set; } = new List<MockupImage>();

    public virtual ICollection<MockupTemplatePrintifyLink> MockupTemplatePrintifyLinks { get; set; } = new List<MockupTemplatePrintifyLink>();

    public virtual ICollection<MockupTemplate> MockupTemplates { get; set; } = new List<MockupTemplate>();

    public virtual ICollection<NotificationAlert> NotificationAlerts { get; set; } = new List<NotificationAlert>();

    public virtual ICollection<PaymentMethod> PaymentMethods { get; set; } = new List<PaymentMethod>();

    public virtual ICollection<PlanAiReview> PlanAiReviews { get; set; } = new List<PlanAiReview>();

    public virtual ICollection<PlanSetting> PlanSettings { get; set; } = new List<PlanSetting>();

    public virtual ICollection<PrintifyIntegration> PrintifyIntegrations { get; set; } = new List<PrintifyIntegration>();

    public virtual ICollection<Product> Products { get; set; } = new List<Product>();

    public virtual ICollection<PromoVideo> PromoVideos { get; set; } = new List<PromoVideo>();

    public virtual ICollection<SellerOpportunity> SellerOpportunities { get; set; } = new List<SellerOpportunity>();

    public virtual SellerResearchProfile? SellerResearchProfile { get; set; }

    public virtual ICollection<StyleArtPreset> StyleArtPresets { get; set; } = new List<StyleArtPreset>();

    public virtual ICollection<SubscriptionFeatureGrant> SubscriptionFeatureGrants { get; set; } = new List<SubscriptionFeatureGrant>();

    public virtual ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();

    public virtual ICollection<SupportTicket> SupportTicketAssignedToNavigations { get; set; } = new List<SupportTicket>();

    public virtual ICollection<SupportTicket> SupportTicketUsers { get; set; } = new List<SupportTicket>();

    public virtual ICollection<SystemAiClipReservation> SystemAiClipReservations { get; set; } = new List<SystemAiClipReservation>();

    public virtual ICollection<SystemApiKeyProvider> SystemApiKeyProviders { get; set; } = new List<SystemApiKeyProvider>();

    public virtual ICollection<SystemApiKey> SystemApiKeys { get; set; } = new List<SystemApiKey>();

    public virtual ICollection<TicketAttachment> TicketAttachments { get; set; } = new List<TicketAttachment>();

    public virtual ICollection<TicketReply> TicketReplies { get; set; } = new List<TicketReply>();

    public virtual ICollection<UsageAllowance> UsageAllowances { get; set; } = new List<UsageAllowance>();

    public virtual ICollection<UsageStatistic> UsageStatistics { get; set; } = new List<UsageStatistic>();

    public virtual UserOnboardingProgress? UserOnboardingProgress { get; set; }

    public virtual UserProfile? UserProfile { get; set; }

    public virtual ICollection<UserRole> UserRoleGrantedByNavigations { get; set; } = new List<UserRole>();

    public virtual ICollection<UserRole> UserRoleUsers { get; set; } = new List<UserRole>();

    public virtual ICollection<WorkflowRunGroup> WorkflowRunGroups { get; set; } = new List<WorkflowRunGroup>();

    public virtual ICollection<WorkflowRun> WorkflowRuns { get; set; } = new List<WorkflowRun>();

    public virtual ICollection<Workflow> Workflows { get; set; } = new List<Workflow>();
}
