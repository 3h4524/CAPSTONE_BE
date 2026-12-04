using System;
using System.Collections.Generic;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Infrastructure.Persistence;

public partial class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<AiCharacterModel> AiCharacterModels { get; set; }

    public virtual DbSet<AiPrompt> AiPrompts { get; set; }

    public virtual DbSet<ApiKey> ApiKeys { get; set; }

    public virtual DbSet<ApiUsageRecord> ApiUsageRecords { get; set; }

    public virtual DbSet<AssistantConversation> AssistantConversations { get; set; }

    public virtual DbSet<AssistantMessage> AssistantMessages { get; set; }

    public virtual DbSet<AssistantPendingAction> AssistantPendingActions { get; set; }

    public virtual DbSet<AuditLog> AuditLogs { get; set; }

    public virtual DbSet<AuthToken> AuthTokens { get; set; }

    public virtual DbSet<Batch> Batches { get; set; }

    public virtual DbSet<BatchJob> BatchJobs { get; set; }

    public virtual DbSet<BatchJobLog> BatchJobLogs { get; set; }

    public virtual DbSet<BatchJobProduct> BatchJobProducts { get; set; }

    public virtual DbSet<DesignImage> DesignImages { get; set; }

    public virtual DbSet<DesignTemplate> DesignTemplates { get; set; }

    public virtual DbSet<EtsyIntegration> EtsyIntegrations { get; set; }

    public virtual DbSet<EtsyUploadLog> EtsyUploadLogs { get; set; }

    public virtual DbSet<ExportPackage> ExportPackages { get; set; }

    public virtual DbSet<ExportPackageItem> ExportPackageItems { get; set; }

    public virtual DbSet<Feature> Features { get; set; }

    public virtual DbSet<FlywaySchemaHistory> FlywaySchemaHistories { get; set; }

    public virtual DbSet<ImageEvalRun> ImageEvalRuns { get; set; }

    public virtual DbSet<Invoice> Invoices { get; set; }

    public virtual DbSet<ListingContent> ListingContents { get; set; }

    public virtual DbSet<ListingDescription> ListingDescriptions { get; set; }

    public virtual DbSet<ListingGenerationHistory> ListingGenerationHistories { get; set; }

    public virtual DbSet<ListingTag> ListingTags { get; set; }

    public virtual DbSet<ListingTagItem> ListingTagItems { get; set; }

    public virtual DbSet<ListingTitle> ListingTitles { get; set; }

    public virtual DbSet<MarketListingSnapshot> MarketListingSnapshots { get; set; }

    public virtual DbSet<MarketOpportunity> MarketOpportunities { get; set; }

    public virtual DbSet<MarketOpportunityEvidence> MarketOpportunityEvidences { get; set; }

    public virtual DbSet<MarketQueryObservation> MarketQueryObservations { get; set; }

    public virtual DbSet<MediaJob> MediaJobs { get; set; }

    public virtual DbSet<MediaJobOutbox> MediaJobOutboxes { get; set; }

    public virtual DbSet<MockupImage> MockupImages { get; set; }

    public virtual DbSet<MockupTemplate> MockupTemplates { get; set; }

    public virtual DbSet<MockupTemplatePrintifyLink> MockupTemplatePrintifyLinks { get; set; }

    public virtual DbSet<ModerationAllowlist> ModerationAllowlists { get; set; }

    public virtual DbSet<ModerationCheck> ModerationChecks { get; set; }

    public virtual DbSet<ModerationSetting> ModerationSettings { get; set; }

    public virtual DbSet<ModerationTerm> ModerationTerms { get; set; }

    public virtual DbSet<MusicTrack> MusicTracks { get; set; }

    public virtual DbSet<NotificationAlert> NotificationAlerts { get; set; }

    public virtual DbSet<NotificationDelivery> NotificationDeliveries { get; set; }

    public virtual DbSet<OpportunityAnalysisRun> OpportunityAnalysisRuns { get; set; }

    public virtual DbSet<PaymentMethod> PaymentMethods { get; set; }

    public virtual DbSet<Permission> Permissions { get; set; }

    public virtual DbSet<PlanAiReview> PlanAiReviews { get; set; }

    public virtual DbSet<PlanFeature> PlanFeatures { get; set; }

    public virtual DbSet<PlanSetting> PlanSettings { get; set; }

    public virtual DbSet<PrintifyColorMap> PrintifyColorMaps { get; set; }

    public virtual DbSet<PrintifyIntegration> PrintifyIntegrations { get; set; }

    public virtual DbSet<PrintifyUploadLog> PrintifyUploadLogs { get; set; }

    public virtual DbSet<Product> Products { get; set; }

    public virtual DbSet<ProductMockupTemplate> ProductMockupTemplates { get; set; }

    public virtual DbSet<PromoVideo> PromoVideos { get; set; }

    public virtual DbSet<PromoVideoScene> PromoVideoScenes { get; set; }

    public virtual DbSet<RagChunk> RagChunks { get; set; }

    public virtual DbSet<RagDocument> RagDocuments { get; set; }

    public virtual DbSet<RagEmbedding> RagEmbeddings { get; set; }

    public virtual DbSet<Role> Roles { get; set; }

    public virtual DbSet<RolePermission> RolePermissions { get; set; }

    public virtual DbSet<SellerOpportunity> SellerOpportunities { get; set; }

    public virtual DbSet<SellerResearchProfile> SellerResearchProfiles { get; set; }

    public virtual DbSet<SeoScore> SeoScores { get; set; }

    public virtual DbSet<ShareHashtag> ShareHashtags { get; set; }

    public virtual DbSet<SocialMediaShare> SocialMediaShares { get; set; }

    public virtual DbSet<StyleArtPreset> StyleArtPresets { get; set; }

    public virtual DbSet<Subscription> Subscriptions { get; set; }

    public virtual DbSet<SubscriptionFeatureGrant> SubscriptionFeatureGrants { get; set; }

    public virtual DbSet<SubscriptionPlan> SubscriptionPlans { get; set; }

    public virtual DbSet<SupportTicket> SupportTickets { get; set; }

    public virtual DbSet<SystemAiClipReservation> SystemAiClipReservations { get; set; }

    public virtual DbSet<SystemApiKey> SystemApiKeys { get; set; }

    public virtual DbSet<SystemApiKeyProvider> SystemApiKeyProviders { get; set; }

    public virtual DbSet<SystemApiKeyRing> SystemApiKeyRings { get; set; }

    public virtual DbSet<TestReportRun> TestReportRuns { get; set; }

    public virtual DbSet<TicketAttachment> TicketAttachments { get; set; }

    public virtual DbSet<TicketReply> TicketReplies { get; set; }

    public virtual DbSet<TranslationEntry> TranslationEntries { get; set; }

    public virtual DbSet<UsageAllowance> UsageAllowances { get; set; }

    public virtual DbSet<UsageStatistic> UsageStatistics { get; set; }

    public virtual DbSet<User> Users { get; set; }

    public virtual DbSet<UserOnboardingProgress> UserOnboardingProgresses { get; set; }

    public virtual DbSet<UserProfile> UserProfiles { get; set; }

    public virtual DbSet<UserRole> UserRoles { get; set; }

    public virtual DbSet<VideoTemplate> VideoTemplates { get; set; }

    public virtual DbSet<Workflow> Workflows { get; set; }

    public virtual DbSet<WorkflowNodeAttempt> WorkflowNodeAttempts { get; set; }

    public virtual DbSet<WorkflowNodeRun> WorkflowNodeRuns { get; set; }

    public virtual DbSet<WorkflowRun> WorkflowRuns { get; set; }

    public virtual DbSet<WorkflowRunGroup> WorkflowRunGroups { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasPostgresExtension("uuid-ossp")
            .HasPostgresExtension("vector");

        modelBuilder.Entity<AiCharacterModel>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ai_character_models_pkey");

            entity.ToTable("ai_character_models");

            entity.HasIndex(e => new { e.IsActive, e.SortOrder, e.Name }, "idx_ai_character_models_catalog").HasFilter("(deleted_at IS NULL)");

            entity.HasIndex(e => e.IsDefault, "ux_ai_character_models_default")
                .IsUnique()
                .HasFilter("((is_default = true) AND (deleted_at IS NULL))");

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.AgeMax).HasColumnName("age_max");
            entity.Property(e => e.AgeMin).HasColumnName("age_min");
            entity.Property(e => e.BodyType)
                .HasMaxLength(50)
                .HasColumnName("body_type");
            entity.Property(e => e.CloudinaryPublicId)
                .HasMaxLength(255)
                .HasColumnName("cloudinary_public_id");
            entity.Property(e => e.Code)
                .HasMaxLength(80)
                .HasColumnName("code");
            entity.Property(e => e.Continent)
                .HasMaxLength(50)
                .HasColumnName("continent");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Description)
                .HasMaxLength(300)
                .HasDefaultValueSql("''::character varying")
                .HasColumnName("description");
            entity.Property(e => e.Gender)
                .HasMaxLength(30)
                .HasColumnName("gender");
            entity.Property(e => e.ImageUrl)
                .HasMaxLength(1000)
                .HasColumnName("image_url");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsDefault)
                .HasDefaultValue(false)
                .HasColumnName("is_default");
            entity.Property(e => e.Name)
                .HasMaxLength(100)
                .HasColumnName("name");
            entity.Property(e => e.PreviewUrl)
                .HasMaxLength(1000)
                .HasColumnName("preview_url");
            entity.Property(e => e.SkinTone)
                .HasMaxLength(50)
                .HasColumnName("skin_tone");
            entity.Property(e => e.SortOrder)
                .HasDefaultValue(0)
                .HasColumnName("sort_order");
            entity.Property(e => e.Translations)
                .HasColumnType("jsonb")
                .HasColumnName("translations");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<AiPrompt>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ai_prompts_pkey");

            entity.ToTable("ai_prompts");

            entity.HasIndex(e => e.BatchJobProductId, "idx_ai_prompts_job_product");

            entity.HasIndex(e => e.ProductId, "idx_ai_prompts_product_id");

            entity.HasIndex(e => new { e.ProductId, e.VersionNumber }, "uq_ai_prompts_product_version").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.BatchJobProductId).HasColumnName("batch_job_product_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DesignTemplateId).HasColumnName("design_template_id");
            entity.Property(e => e.FewShotExamples)
                .HasColumnType("jsonb")
                .HasColumnName("few_shot_examples");
            entity.Property(e => e.GeneratedPrompt).HasColumnName("generated_prompt");
            entity.Property(e => e.IsApprovedByUser)
                .HasDefaultValue(false)
                .HasColumnName("is_approved_by_user");
            entity.Property(e => e.ModifiedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("modified_at");
            entity.Property(e => e.OriginalDescription).HasColumnName("original_description");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.SystemPrompt).HasColumnName("system_prompt");
            entity.Property(e => e.UserNotes).HasColumnName("user_notes");
            entity.Property(e => e.VersionNumber)
                .HasDefaultValue(1)
                .HasColumnName("version_number");

            entity.HasOne(d => d.BatchJobProduct).WithMany(p => p.AiPrompts)
                .HasForeignKey(d => d.BatchJobProductId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_ai_prompts_job_product");

            entity.HasOne(d => d.DesignTemplate).WithMany(p => p.AiPrompts)
                .HasForeignKey(d => d.DesignTemplateId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("ai_prompts_design_template_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.AiPrompts)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("ai_prompts_product_id_fkey");
        });

        modelBuilder.Entity<ApiKey>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("api_keys_pkey");

            entity.ToTable("api_keys");

            entity.HasIndex(e => e.ServiceProvider, "idx_api_keys_service_provider");

            entity.HasIndex(e => e.UserId, "idx_api_keys_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AuthType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'api_key'::character varying")
                .HasColumnName("auth_type");
            entity.Property(e => e.ConnectedAccountName)
                .HasMaxLength(200)
                .HasColumnName("connected_account_name");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedByIp)
                .HasMaxLength(45)
                .HasColumnName("created_by_ip");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Environment)
                .HasMaxLength(50)
                .HasColumnName("environment");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.KeyIdentifier)
                .HasMaxLength(100)
                .HasColumnName("key_identifier");
            entity.Property(e => e.KeyLast4)
                .HasMaxLength(4)
                .HasColumnName("key_last_4");
            entity.Property(e => e.KeyValueEncrypted).HasColumnName("key_value_encrypted");
            entity.Property(e => e.LastCheckSucceeded)
                .HasComment("NULL means no recorded connectivity result; written by the credential validation flow.")
                .HasColumnName("last_check_succeeded");
            entity.Property(e => e.LastCheckedAt).HasColumnName("last_checked_at");
            entity.Property(e => e.LastUsedAt).HasColumnName("last_used_at");
            entity.Property(e => e.ServiceProvider)
                .HasMaxLength(50)
                .HasColumnName("service_provider");
            entity.Property(e => e.UsageCount)
                .HasDefaultValue(0)
                .HasColumnName("usage_count");
            entity.Property(e => e.UsageLimit).HasColumnName("usage_limit");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.ApiKeys)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("api_keys_user_id_fkey");
        });

        modelBuilder.Entity<ApiUsageRecord>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("api_usage_records_pkey");

            entity.ToTable("api_usage_records");

            entity.HasIndex(e => e.BatchJobId, "idx_api_usage_batch_job_id");

            entity.HasIndex(e => new { e.Provider, e.Feature }, "idx_api_usage_provider_feature");

            entity.HasIndex(e => e.ProviderRequestId, "idx_api_usage_provider_request_id");

            entity.HasIndex(e => new { e.UserId, e.CreatedAt }, "idx_api_usage_user_created");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.CostUsd)
                .HasPrecision(12, 6)
                .HasColumnName("cost_usd");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.ErrorCode)
                .HasMaxLength(100)
                .HasColumnName("error_code");
            entity.Property(e => e.Feature)
                .HasMaxLength(50)
                .HasColumnName("feature");
            entity.Property(e => e.LatencyMs).HasColumnName("latency_ms");
            entity.Property(e => e.ModelName)
                .HasMaxLength(100)
                .HasColumnName("model_name");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.Provider)
                .HasMaxLength(50)
                .HasColumnName("provider");
            entity.Property(e => e.ProviderRequestId)
                .HasMaxLength(255)
                .HasColumnName("provider_request_id");
            entity.Property(e => e.RequestUnits)
                .HasDefaultValue(1)
                .HasColumnName("request_units");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasColumnName("status");
            entity.Property(e => e.TokensInput).HasColumnName("tokens_input");
            entity.Property(e => e.TokensOutput).HasColumnName("tokens_output");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.ApiUsageRecords)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("api_usage_records_batch_job_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.ApiUsageRecords)
                .HasForeignKey(d => d.ProductId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("api_usage_records_product_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.ApiUsageRecords)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("api_usage_records_user_id_fkey");
        });

        modelBuilder.Entity<AssistantConversation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("assistant_conversations_pkey");

            entity.ToTable("assistant_conversations");

            entity.HasIndex(e => new { e.UserId, e.UpdatedAt }, "idx_assistant_conversations_user_updated")
                .IsDescending(false, true)
                .HasFilter("(deleted_at IS NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Title)
                .HasMaxLength(200)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.AssistantConversations)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("assistant_conversations_user_id_fkey");
        });

        modelBuilder.Entity<AssistantMessage>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("assistant_messages_pkey");

            entity.ToTable("assistant_messages");

            entity.HasIndex(e => new { e.ConversationId, e.CreatedAt }, "idx_assistant_messages_conversation_created");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.Content)
                .HasDefaultValueSql("''::text")
                .HasColumnName("content");
            entity.Property(e => e.ConversationId).HasColumnName("conversation_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.InputTokens).HasColumnName("input_tokens");
            entity.Property(e => e.Metadata)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("metadata");
            entity.Property(e => e.Model)
                .HasMaxLength(100)
                .HasColumnName("model");
            entity.Property(e => e.OutputTokens).HasColumnName("output_tokens");
            entity.Property(e => e.Role)
                .HasMaxLength(20)
                .HasColumnName("role");

            entity.HasOne(d => d.Conversation).WithMany(p => p.AssistantMessages)
                .HasForeignKey(d => d.ConversationId)
                .HasConstraintName("assistant_messages_conversation_id_fkey");
        });

        modelBuilder.Entity<AssistantPendingAction>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("assistant_pending_actions_pkey");

            entity.ToTable("assistant_pending_actions");

            entity.HasIndex(e => e.ConversationId, "idx_assistant_pending_actions_conversation");

            entity.HasIndex(e => new { e.UserId, e.Status }, "idx_assistant_pending_actions_user_status");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.Arguments)
                .HasColumnType("jsonb")
                .HasColumnName("arguments");
            entity.Property(e => e.ConversationId).HasColumnName("conversation_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");
            entity.Property(e => e.Result)
                .HasColumnType("jsonb")
                .HasColumnName("result");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.Summary).HasColumnName("summary");
            entity.Property(e => e.Title)
                .HasMaxLength(200)
                .HasColumnName("title");
            entity.Property(e => e.ToolName)
                .HasMaxLength(100)
                .HasColumnName("tool_name");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.Conversation).WithMany(p => p.AssistantPendingActions)
                .HasForeignKey(d => d.ConversationId)
                .HasConstraintName("assistant_pending_actions_conversation_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.AssistantPendingActions)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("assistant_pending_actions_user_id_fkey");
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("audit_logs_pkey");

            entity.ToTable("audit_logs");

            entity.HasIndex(e => e.ActorUserId, "idx_audit_logs_actor_user_id");

            entity.HasIndex(e => e.CreatedAt, "idx_audit_logs_created_at");

            entity.HasIndex(e => new { e.ResourceType, e.ResourceId }, "idx_audit_logs_resource");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ActionType)
                .HasMaxLength(100)
                .HasColumnName("action_type");
            entity.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.IpAddress).HasColumnName("ip_address");
            entity.Property(e => e.NewValue)
                .HasColumnType("jsonb")
                .HasColumnName("new_value");
            entity.Property(e => e.OldValue)
                .HasColumnType("jsonb")
                .HasColumnName("old_value");
            entity.Property(e => e.ResourceId).HasColumnName("resource_id");
            entity.Property(e => e.ResourceType)
                .HasMaxLength(100)
                .HasColumnName("resource_type");
            entity.Property(e => e.UserAgent).HasColumnName("user_agent");

            entity.HasOne(d => d.ActorUser).WithMany(p => p.AuditLogs)
                .HasForeignKey(d => d.ActorUserId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("audit_logs_actor_user_id_fkey");
        });

        modelBuilder.Entity<AuthToken>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("auth_tokens_pkey");

            entity.ToTable("auth_tokens");

            entity.HasIndex(e => e.TokenHash, "auth_tokens_token_hash_key").IsUnique();

            entity.HasIndex(e => e.ExpiresAt, "idx_auth_tokens_expires_at");

            entity.HasIndex(e => new { e.UserId, e.TokenType }, "idx_auth_tokens_user_type");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedByIp)
                .HasMaxLength(45)
                .HasColumnName("created_by_ip");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.RevokedAt).HasColumnName("revoked_at");
            entity.Property(e => e.TokenHash)
                .HasMaxLength(255)
                .HasColumnName("token_hash");
            entity.Property(e => e.TokenType)
                .HasMaxLength(50)
                .HasColumnName("token_type");
            entity.Property(e => e.UsedAt).HasColumnName("used_at");
            entity.Property(e => e.UserAgent).HasColumnName("user_agent");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.AuthTokens)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("auth_tokens_user_id_fkey");
        });

        modelBuilder.Entity<Batch>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("batches_pkey");

            entity.ToTable("batches");

            entity.HasIndex(e => new { e.UserId, e.CreatedAt }, "idx_batches_user_created").IsDescending(false, true);

            entity.HasIndex(e => new { e.Id, e.UserId }, "uq_batches_id_user").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DefaultNiche)
                .HasMaxLength(150)
                .HasColumnName("default_niche");
            entity.Property(e => e.DefaultProductType)
                .HasMaxLength(50)
                .HasColumnName("default_product_type");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.InputMethod)
                .HasMaxLength(20)
                .HasColumnName("input_method");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasDefaultValueSql("'draft'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.Batches)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("batches_user_id_fkey");
        });

        modelBuilder.Entity<BatchJob>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("batch_jobs_pkey");

            entity.ToTable("batch_jobs");

            entity.HasIndex(e => new { e.BatchId, e.CreatedAt }, "idx_batch_jobs_batch_created").IsDescending(false, true);

            entity.HasIndex(e => e.CreatedAt, "idx_batch_jobs_created_at");

            entity.HasIndex(e => e.StartedAt, "idx_batch_jobs_started_at");

            entity.HasIndex(e => e.Status, "idx_batch_jobs_status");

            entity.HasIndex(e => e.UserId, "idx_batch_jobs_user_id");

            entity.HasIndex(e => new { e.UserId, e.Status }, "idx_batch_jobs_user_status");

            entity.HasIndex(e => new { e.Id, e.BatchId }, "uq_batch_jobs_id_batch").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ActualCostUsd)
                .HasPrecision(12, 6)
                .HasDefaultValueSql("0")
                .HasColumnName("actual_cost_usd");
            entity.Property(e => e.BatchId).HasColumnName("batch_id");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.Config)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("config");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.EstimatedCompletionTime).HasColumnName("estimated_completion_time");
            entity.Property(e => e.EstimatedCostUsd)
                .HasPrecision(10, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("estimated_cost_usd");
            entity.Property(e => e.FailedProducts)
                .HasDefaultValue(0)
                .HasColumnName("failed_products");
            entity.Property(e => e.JobType)
                .HasMaxLength(40)
                .HasDefaultValueSql("'legacy'::character varying")
                .HasColumnName("job_type");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.Priority)
                .HasMaxLength(50)
                .HasDefaultValueSql("'normal'::character varying")
                .HasColumnName("priority");
            entity.Property(e => e.ProcessedProducts)
                .HasDefaultValue(0)
                .HasColumnName("processed_products");
            entity.Property(e => e.ProgressPercentage)
                .HasPrecision(5, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("progress_percentage");
            entity.Property(e => e.SkippedProducts)
                .HasDefaultValue(0)
                .HasColumnName("skipped_products");
            entity.Property(e => e.SourceFileHash)
                .HasMaxLength(64)
                .HasColumnName("source_file_hash");
            entity.Property(e => e.SourceFileType)
                .HasMaxLength(50)
                .HasColumnName("source_file_type");
            entity.Property(e => e.SourceFileUrl).HasColumnName("source_file_url");
            entity.Property(e => e.StartedAt).HasColumnName("started_at");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValueSql("'draft'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.TotalProducts)
                .HasDefaultValue(0)
                .HasColumnName("total_products");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.BatchJobs)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("batch_jobs_user_id_fkey");

            entity.HasOne(d => d.Batch).WithMany(p => p.BatchJobs)
                .HasPrincipalKey(p => new { p.Id, p.UserId })
                .HasForeignKey(d => new { d.BatchId, d.UserId })
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_batch_jobs_batch_owner");
        });

        modelBuilder.Entity<BatchJobLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("batch_job_logs_pkey");

            entity.ToTable("batch_job_logs");

            entity.HasIndex(e => e.BatchJobId, "idx_batch_job_logs_batch_job_id");

            entity.HasIndex(e => e.CreatedAt, "idx_batch_job_logs_created_at");

            entity.HasIndex(e => e.LogLevel, "idx_batch_job_logs_log_level");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ApiUsageRecordId).HasColumnName("api_usage_record_id");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.BatchJobProductId).HasColumnName("batch_job_product_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Details)
                .HasColumnType("jsonb")
                .HasColumnName("details");
            entity.Property(e => e.DurationMs).HasColumnName("duration_ms");
            entity.Property(e => e.EventType)
                .HasMaxLength(100)
                .HasColumnName("event_type");
            entity.Property(e => e.LogLevel)
                .HasMaxLength(50)
                .HasColumnName("log_level");
            entity.Property(e => e.Message).HasColumnName("message");

            entity.HasOne(d => d.ApiUsageRecord).WithMany(p => p.BatchJobLogs)
                .HasForeignKey(d => d.ApiUsageRecordId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("batch_job_logs_api_usage_record_id_fkey");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.BatchJobLogs)
                .HasForeignKey(d => d.BatchJobId)
                .HasConstraintName("batch_job_logs_batch_job_id_fkey");

            entity.HasOne(d => d.BatchJobProduct).WithMany(p => p.BatchJobLogs)
                .HasForeignKey(d => d.BatchJobProductId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("batch_job_logs_batch_job_product_id_fkey");
        });

        modelBuilder.Entity<BatchJobProduct>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("batch_job_products_pkey");

            entity.ToTable("batch_job_products");

            entity.HasIndex(e => e.BatchId, "idx_batch_job_products_batch");

            entity.HasIndex(e => e.BatchJobId, "idx_batch_job_products_batch_job_id");

            entity.HasIndex(e => new { e.BatchJobId, e.Status }, "idx_batch_job_products_batch_status");

            entity.HasIndex(e => e.ProductId, "idx_batch_job_products_product_id");

            entity.HasIndex(e => e.Status, "idx_batch_job_products_status");

            entity.HasIndex(e => new { e.BatchJobId, e.SequenceOrder }, "uq_batch_job_product_order").IsUnique();

            entity.HasIndex(e => new { e.Id, e.ProductId }, "uq_batch_job_products_id_product").IsUnique();

            entity.HasIndex(e => new { e.BatchJobId, e.ProductId }, "uq_batch_job_products_job_product")
                .IsUnique()
                .HasFilter("(product_id IS NOT NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.BatchId).HasColumnName("batch_id");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CurrentStep)
                .HasMaxLength(50)
                .HasColumnName("current_step");
            entity.Property(e => e.CustomArtStyle).HasColumnName("custom_art_style");
            entity.Property(e => e.CustomInstructions).HasColumnName("custom_instructions");
            entity.Property(e => e.CustomMoodTone).HasColumnName("custom_mood_tone");
            entity.Property(e => e.CustomNegativeTerms).HasColumnName("custom_negative_terms");
            entity.Property(e => e.CustomSubject).HasColumnName("custom_subject");
            entity.Property(e => e.DurationSeconds)
                .HasPrecision(10, 2)
                .HasColumnName("duration_seconds");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.RawRowData)
                .HasColumnType("jsonb")
                .HasColumnName("raw_row_data");
            entity.Property(e => e.RetryCount)
                .HasDefaultValue(0)
                .HasColumnName("retry_count");
            entity.Property(e => e.SequenceOrder).HasColumnName("sequence_order");
            entity.Property(e => e.SourceRowIndex).HasColumnName("source_row_index");
            entity.Property(e => e.StartedAt).HasColumnName("started_at");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Product).WithMany(p => p.BatchJobProducts)
                .HasPrincipalKey(p => new { p.BatchId, p.Id })
                .HasForeignKey(d => new { d.BatchId, d.ProductId })
                .HasConstraintName("fk_batch_job_products_product_batch");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.BatchJobProducts)
                .HasPrincipalKey(p => new { p.Id, p.BatchId })
                .HasForeignKey(d => new { d.BatchJobId, d.BatchId })
                .HasConstraintName("fk_batch_job_products_job_batch");
        });

        modelBuilder.Entity<DesignImage>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("design_images_pkey");

            entity.ToTable("design_images");

            entity.HasIndex(e => e.ApprovalStatus, "idx_design_images_approval_status");

            entity.HasIndex(e => e.CreatedAt, "idx_design_images_created_at");

            entity.HasIndex(e => e.IsFinal, "idx_design_images_is_final");

            entity.HasIndex(e => e.BatchJobProductId, "idx_design_images_job_product");

            entity.HasIndex(e => e.ProductId, "idx_design_images_product_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AiPromptId).HasColumnName("ai_prompt_id");
            entity.Property(e => e.ApiUsageRecordId).HasColumnName("api_usage_record_id");
            entity.Property(e => e.ApprovalStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("approval_status");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.BatchJobProductId).HasColumnName("batch_job_product_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.FileFormat)
                .HasMaxLength(10)
                .HasColumnName("file_format");
            entity.Property(e => e.FileSizeMb)
                .HasPrecision(10, 2)
                .HasColumnName("file_size_mb");
            entity.Property(e => e.GenerationMetadata)
                .HasColumnType("jsonb")
                .HasColumnName("generation_metadata");
            entity.Property(e => e.GenerationTimeSeconds)
                .HasPrecision(10, 3)
                .HasColumnName("generation_time_seconds");
            entity.Property(e => e.ImageGeneratorModel)
                .HasMaxLength(100)
                .HasColumnName("image_generator_model");
            entity.Property(e => e.ImageHeightPx).HasColumnName("image_height_px");
            entity.Property(e => e.ImageUrl).HasColumnName("image_url");
            entity.Property(e => e.ImageWidthPx).HasColumnName("image_width_px");
            entity.Property(e => e.IsFinal)
                .HasDefaultValue(false)
                .HasColumnName("is_final");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.QualityScore)
                .HasPrecision(3, 2)
                .HasColumnName("quality_score");
            entity.Property(e => e.StorageKey)
                .HasMaxLength(500)
                .HasColumnName("storage_key");
            entity.Property(e => e.StorageProvider)
                .HasMaxLength(50)
                .HasDefaultValueSql("'s3'::character varying")
                .HasColumnName("storage_provider");
            entity.Property(e => e.UserRating).HasColumnName("user_rating");
            entity.Property(e => e.VariationIndex)
                .HasDefaultValue(1)
                .HasColumnName("variation_index");

            entity.HasOne(d => d.AiPrompt).WithMany(p => p.DesignImages)
                .HasForeignKey(d => d.AiPromptId)
                .HasConstraintName("design_images_ai_prompt_id_fkey");

            entity.HasOne(d => d.ApiUsageRecord).WithMany(p => p.DesignImages)
                .HasForeignKey(d => d.ApiUsageRecordId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("design_images_api_usage_record_id_fkey");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.DesignImages)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("design_images_batch_job_id_fkey");

            entity.HasOne(d => d.BatchJobProduct).WithMany(p => p.DesignImages)
                .HasForeignKey(d => d.BatchJobProductId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_design_images_job_product");

            entity.HasOne(d => d.Product).WithMany(p => p.DesignImages)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("design_images_product_id_fkey");
        });

        modelBuilder.Entity<DesignTemplate>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("design_templates_pkey");

            entity.ToTable("design_templates");

            entity.HasIndex(e => e.ArtStyle, "idx_design_templates_art_style");

            entity.HasIndex(e => e.Type, "idx_design_templates_type");

            entity.HasIndex(e => e.UserId, "idx_design_templates_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ArtStyle)
                .HasMaxLength(100)
                .HasColumnName("art_style");
            entity.Property(e => e.BasePrompt).HasColumnName("base_prompt");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.ExamplePrompts)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("example_prompts");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsSystemTemplate)
                .HasDefaultValue(false)
                .HasColumnName("is_system_template");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.NegativePrompt).HasColumnName("negative_prompt");
            entity.Property(e => e.NicheCategory)
                .HasMaxLength(255)
                .HasColumnName("niche_category");
            entity.Property(e => e.PreviewImageUrl).HasColumnName("preview_image_url");
            entity.Property(e => e.StyleDescription).HasColumnName("style_description");
            entity.Property(e => e.Translations)
                .HasColumnType("jsonb")
                .HasColumnName("translations");
            entity.Property(e => e.Type)
                .HasMaxLength(50)
                .HasColumnName("type");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UsageCount)
                .HasDefaultValue(0)
                .HasColumnName("usage_count");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.DesignTemplates)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("design_templates_user_id_fkey");
        });

        modelBuilder.Entity<EtsyIntegration>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("etsy_integrations_pkey");

            entity.ToTable("etsy_integrations");

            entity.HasIndex(e => e.EtsyShopId, "idx_etsy_integrations_shop_id");

            entity.HasIndex(e => e.UserId, "idx_etsy_integrations_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.EtsyOauthTokenEncrypted).HasColumnName("etsy_oauth_token_encrypted");
            entity.Property(e => e.EtsyRefreshTokenEncrypted).HasColumnName("etsy_refresh_token_encrypted");
            entity.Property(e => e.EtsyShopId)
                .HasMaxLength(255)
                .HasColumnName("etsy_shop_id");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsDefault)
                .HasDefaultValue(false)
                .HasColumnName("is_default");
            entity.Property(e => e.LastSyncAt).HasColumnName("last_sync_at");
            entity.Property(e => e.OauthExpiresAt).HasColumnName("oauth_expires_at");
            entity.Property(e => e.ShopName)
                .HasMaxLength(255)
                .HasColumnName("shop_name");
            entity.Property(e => e.TotalListingsCreated)
                .HasDefaultValue(0)
                .HasColumnName("total_listings_created");
            entity.Property(e => e.TotalListingsUpdated)
                .HasDefaultValue(0)
                .HasColumnName("total_listings_updated");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.EtsyIntegrations)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("etsy_integrations_user_id_fkey");
        });

        modelBuilder.Entity<EtsyUploadLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("etsy_upload_logs_pkey");

            entity.ToTable("etsy_upload_logs");

            entity.HasIndex(e => e.EtsyIntegrationId, "idx_etsy_upload_logs_integration_id");

            entity.HasIndex(e => e.ProductId, "idx_etsy_upload_logs_product_id");

            entity.HasIndex(e => e.UploadStatus, "idx_etsy_upload_logs_status");

            entity.HasIndex(e => new { e.EtsyIntegrationId, e.IdempotencyKey }, "uq_etsy_idempotency").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ApiResponse)
                .HasColumnType("jsonb")
                .HasColumnName("api_response");
            entity.Property(e => e.AttemptedAt).HasColumnName("attempted_at");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.ConfirmedByUserAt).HasColumnName("confirmed_by_user_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.EtsyIntegrationId).HasColumnName("etsy_integration_id");
            entity.Property(e => e.EtsyListingId)
                .HasMaxLength(255)
                .HasColumnName("etsy_listing_id");
            entity.Property(e => e.IdempotencyKey)
                .HasMaxLength(255)
                .HasColumnName("idempotency_key");
            entity.Property(e => e.ListingState)
                .HasMaxLength(50)
                .HasDefaultValueSql("'draft'::character varying")
                .HasColumnName("listing_state");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.PublishImmediately)
                .HasDefaultValue(false)
                .HasColumnName("publish_immediately");
            entity.Property(e => e.RetryCount)
                .HasDefaultValue(0)
                .HasColumnName("retry_count");
            entity.Property(e => e.UploadPayload)
                .HasColumnType("jsonb")
                .HasColumnName("upload_payload");
            entity.Property(e => e.UploadStatus)
                .HasMaxLength(50)
                .HasColumnName("upload_status");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.EtsyUploadLogs)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("etsy_upload_logs_batch_job_id_fkey");

            entity.HasOne(d => d.EtsyIntegration).WithMany(p => p.EtsyUploadLogs)
                .HasForeignKey(d => d.EtsyIntegrationId)
                .HasConstraintName("etsy_upload_logs_etsy_integration_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.EtsyUploadLogs)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("etsy_upload_logs_product_id_fkey");
        });

        modelBuilder.Entity<ExportPackage>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("export_packages_pkey");

            entity.ToTable("export_packages");

            entity.HasIndex(e => e.BatchJobId, "idx_export_packages_batch_job_id");

            entity.HasIndex(e => e.ExpiresAt, "idx_export_packages_expires_at");

            entity.HasIndex(e => e.Status, "idx_export_packages_status");

            entity.HasIndex(e => e.UserId, "idx_export_packages_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CreationTimeSeconds)
                .HasPrecision(10, 2)
                .HasColumnName("creation_time_seconds");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.DownloadUrl).HasColumnName("download_url");
            entity.Property(e => e.DownloadedAt).HasColumnName("downloaded_at");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.FileSizeMb)
                .HasPrecision(10, 2)
                .HasColumnName("file_size_mb");
            entity.Property(e => e.Manifest)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("manifest");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValueSql("'preparing'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.StorageKey)
                .HasMaxLength(500)
                .HasColumnName("storage_key");
            entity.Property(e => e.StorageProvider)
                .HasMaxLength(50)
                .HasDefaultValueSql("'s3'::character varying")
                .HasColumnName("storage_provider");
            entity.Property(e => e.Type)
                .HasMaxLength(50)
                .HasColumnName("type");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.WorkflowRunId).HasColumnName("workflow_run_id");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.ExportPackages)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("export_packages_batch_job_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.ExportPackages)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("export_packages_user_id_fkey");

            entity.HasOne(d => d.WorkflowRun).WithMany(p => p.ExportPackages)
                .HasForeignKey(d => d.WorkflowRunId)
                .HasConstraintName("export_packages_workflow_run_id_fkey");
        });

        modelBuilder.Entity<ExportPackageItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("export_package_items_pkey");

            entity.ToTable("export_package_items");

            entity.HasIndex(e => e.ProductId, "idx_export_package_items_product_id");

            entity.HasIndex(e => e.ItemStatus, "idx_export_package_items_status");

            entity.HasIndex(e => new { e.ExportPackageId, e.ProductId }, "uq_export_package_product").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.ExportPackageId).HasColumnName("export_package_id");
            entity.Property(e => e.FolderPathInZip)
                .HasMaxLength(500)
                .HasColumnName("folder_path_in_zip");
            entity.Property(e => e.IncludeDesignImages)
                .HasDefaultValue(true)
                .HasColumnName("include_design_images");
            entity.Property(e => e.IncludeListingContent)
                .HasDefaultValue(true)
                .HasColumnName("include_listing_content");
            entity.Property(e => e.IncludeMockupImages)
                .HasDefaultValue(true)
                .HasColumnName("include_mockup_images");
            entity.Property(e => e.IncludePromoVideo)
                .HasDefaultValue(true)
                .HasColumnName("include_promo_video");
            entity.Property(e => e.ItemStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("item_status");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.PromoVideoId).HasColumnName("promo_video_id");

            entity.HasOne(d => d.ExportPackage).WithMany(p => p.ExportPackageItems)
                .HasForeignKey(d => d.ExportPackageId)
                .HasConstraintName("export_package_items_export_package_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.ExportPackageItems)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("export_package_items_product_id_fkey");

            entity.HasOne(d => d.PromoVideo).WithMany(p => p.ExportPackageItems)
                .HasForeignKey(d => d.PromoVideoId)
                .HasConstraintName("export_package_items_promo_video_id_fkey");
        });

        modelBuilder.Entity<Feature>(entity =>
        {
            entity.HasKey(e => e.Code).HasName("pk_features");

            entity.ToTable("features");

            entity.Property(e => e.Code)
                .HasMaxLength(100)
                .HasColumnName("code");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DefaultLimit).HasColumnName("default_limit");
            entity.Property(e => e.Description)
                .HasDefaultValueSql("''::text")
                .HasColumnName("description");
            entity.Property(e => e.GroupName)
                .HasMaxLength(60)
                .HasColumnName("group_name");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Kind)
                .HasMaxLength(10)
                .HasColumnName("kind");
            entity.Property(e => e.Label)
                .HasMaxLength(120)
                .HasColumnName("label");
            entity.Property(e => e.SortOrder)
                .HasDefaultValue(0)
                .HasColumnName("sort_order");
            entity.Property(e => e.Translations)
                .HasColumnType("jsonb")
                .HasColumnName("translations");
            entity.Property(e => e.TrialAvailable)
                .HasDefaultValue(true)
                .HasColumnName("trial_available");
            entity.Property(e => e.Unit)
                .HasMaxLength(40)
                .HasColumnName("unit");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.Features)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_features_updated_by");
        });

        modelBuilder.Entity<FlywaySchemaHistory>(entity =>
        {
            entity.HasKey(e => e.InstalledRank).HasName("flyway_schema_history_pk");

            entity.ToTable("flyway_schema_history");

            entity.HasIndex(e => e.Success, "flyway_schema_history_s_idx");

            entity.Property(e => e.InstalledRank)
                .ValueGeneratedNever()
                .HasColumnName("installed_rank");
            entity.Property(e => e.Checksum).HasColumnName("checksum");
            entity.Property(e => e.Description)
                .HasMaxLength(200)
                .HasColumnName("description");
            entity.Property(e => e.ExecutionTime).HasColumnName("execution_time");
            entity.Property(e => e.InstalledBy)
                .HasMaxLength(100)
                .HasColumnName("installed_by");
            entity.Property(e => e.InstalledOn)
                .HasDefaultValueSql("now()")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("installed_on");
            entity.Property(e => e.Script)
                .HasMaxLength(1000)
                .HasColumnName("script");
            entity.Property(e => e.Success).HasColumnName("success");
            entity.Property(e => e.Type)
                .HasMaxLength(20)
                .HasColumnName("type");
            entity.Property(e => e.Version)
                .HasMaxLength(50)
                .HasColumnName("version");
        });

        modelBuilder.Entity<ImageEvalRun>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("pk_image_eval_runs");

            entity.ToTable("image_eval_runs");

            entity.HasIndex(e => e.CreatedAt, "ix_image_eval_runs_created_at").IsDescending();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ImageCount)
                .HasDefaultValue(0)
                .HasColumnName("image_count");
            entity.Property(e => e.Name)
                .HasMaxLength(200)
                .HasColumnName("name");
            entity.Property(e => e.Notes).HasColumnName("notes");
            entity.Property(e => e.ProductCount)
                .HasDefaultValue(0)
                .HasColumnName("product_count");
            entity.Property(e => e.Report)
                .HasColumnType("jsonb")
                .HasColumnName("report");
            entity.Property(e => e.UploadedBy)
                .HasMaxLength(320)
                .HasColumnName("uploaded_by");
            entity.Property(e => e.VersionCount)
                .HasDefaultValue(0)
                .HasColumnName("version_count");
        });

        modelBuilder.Entity<Invoice>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("invoices_pkey");

            entity.ToTable("invoices");

            entity.HasIndex(e => e.CreatedAt, "idx_invoices_created_at");

            entity.HasIndex(e => e.Status, "idx_invoices_status");

            entity.HasIndex(e => e.UserId, "idx_invoices_user_id");

            entity.HasIndex(e => e.InvoiceNumber, "invoices_invoice_number_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AmountUsd)
                .HasPrecision(10, 2)
                .HasColumnName("amount_usd");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DueDate).HasColumnName("due_date");
            entity.Property(e => e.InvoiceDate).HasColumnName("invoice_date");
            entity.Property(e => e.InvoiceNumber)
                .HasMaxLength(50)
                .HasColumnName("invoice_number");
            entity.Property(e => e.Items)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("items");
            entity.Property(e => e.PaymentDate).HasColumnName("payment_date");
            entity.Property(e => e.PayosOrderCode).HasColumnName("payos_order_code");
            entity.Property(e => e.PayosPaymentLinkId).HasColumnName("payos_payment_link_id");
            entity.Property(e => e.PayosQrCode).HasColumnName("payos_qr_code");
            entity.Property(e => e.PdfUrl).HasColumnName("pdf_url");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValueSql("'draft'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.StripeInvoiceId)
                .HasMaxLength(255)
                .HasColumnName("stripe_invoice_id");
            entity.Property(e => e.SubscriptionId).HasColumnName("subscription_id");
            entity.Property(e => e.TaxAmount)
                .HasPrecision(10, 2)
                .HasColumnName("tax_amount");
            entity.Property(e => e.TotalAmount)
                .HasPrecision(10, 2)
                .HasColumnName("total_amount");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.Subscription).WithMany(p => p.Invoices)
                .HasForeignKey(d => d.SubscriptionId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("invoices_subscription_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.Invoices)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("invoices_user_id_fkey");
        });

        modelBuilder.Entity<ListingContent>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("listing_contents_pkey");

            entity.ToTable("listing_contents");

            entity.HasIndex(e => e.ApprovalStatus, "idx_listing_contents_approval_status");

            entity.HasIndex(e => e.BatchJobProductId, "idx_listing_contents_job_product");

            entity.HasIndex(e => e.ProductId, "idx_listing_contents_product_id");

            entity.HasIndex(e => e.ProductId, "listing_contents_product_id_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AiModelUsed)
                .HasMaxLength(100)
                .HasColumnName("ai_model_used");
            entity.Property(e => e.ApiUsageRecordId).HasColumnName("api_usage_record_id");
            entity.Property(e => e.ApprovalStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("approval_status");
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.BatchJobProductId).HasColumnName("batch_job_product_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.GenerationTimeSeconds)
                .HasPrecision(10, 2)
                .HasColumnName("generation_time_seconds");
            entity.Property(e => e.ModelVersion)
                .HasMaxLength(50)
                .HasColumnName("model_version");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.ApiUsageRecord).WithMany(p => p.ListingContents)
                .HasForeignKey(d => d.ApiUsageRecordId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("listing_contents_api_usage_record_id_fkey");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.ListingContents)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("listing_contents_batch_job_id_fkey");

            entity.HasOne(d => d.BatchJobProduct).WithMany(p => p.ListingContents)
                .HasForeignKey(d => d.BatchJobProductId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_listing_contents_job_product");

            entity.HasOne(d => d.Product).WithOne(p => p.ListingContent)
                .HasForeignKey<ListingContent>(d => d.ProductId)
                .HasConstraintName("listing_contents_product_id_fkey");
        });

        modelBuilder.Entity<ListingDescription>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("listing_descriptions_pkey");

            entity.ToTable("listing_descriptions");

            entity.HasIndex(e => new { e.ListingContentId, e.VersionNumber }, "uq_listing_descriptions_version").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AiGeneratedDescription).HasColumnName("ai_generated_description");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CurrentDescription).HasColumnName("current_description");
            entity.Property(e => e.IsUserEdited)
                .HasDefaultValue(false)
                .HasColumnName("is_user_edited");
            entity.Property(e => e.KeywordDensityOptimal).HasColumnName("keyword_density_optimal");
            entity.Property(e => e.ListingContentId).HasColumnName("listing_content_id");
            entity.Property(e => e.ModifiedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("modified_at");
            entity.Property(e => e.SeoScore)
                .HasPrecision(5, 2)
                .HasColumnName("seo_score");
            entity.Property(e => e.StructureFollowed)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("structure_followed");
            entity.Property(e => e.VersionNumber)
                .HasDefaultValue(1)
                .HasColumnName("version_number");
            entity.Property(e => e.WordCount).HasColumnName("word_count");

            entity.HasOne(d => d.ListingContent).WithMany(p => p.ListingDescriptions)
                .HasForeignKey(d => d.ListingContentId)
                .HasConstraintName("listing_descriptions_listing_content_id_fkey");
        });

        modelBuilder.Entity<ListingGenerationHistory>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("listing_generation_history_pkey");

            entity.ToTable("listing_generation_history");

            entity.HasIndex(e => new { e.ListingContentId, e.GenerationNumber }, "uq_listing_generation_number").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AdjustmentHint).HasColumnName("adjustment_hint");
            entity.Property(e => e.ApiUsageRecordId).HasColumnName("api_usage_record_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DescriptionGenerated).HasColumnName("description_generated");
            entity.Property(e => e.FeedbackNotes).HasColumnName("feedback_notes");
            entity.Property(e => e.GenerationNumber).HasColumnName("generation_number");
            entity.Property(e => e.ListingContentId).HasColumnName("listing_content_id");
            entity.Property(e => e.PromptUsed).HasColumnName("prompt_used");
            entity.Property(e => e.RawAiResponse).HasColumnName("raw_ai_response");
            entity.Property(e => e.TagsGenerated).HasColumnName("tags_generated");
            entity.Property(e => e.TitleGenerated)
                .HasMaxLength(140)
                .HasColumnName("title_generated");
            entity.Property(e => e.UserAction)
                .HasMaxLength(100)
                .HasColumnName("user_action");

            entity.HasOne(d => d.ApiUsageRecord).WithMany(p => p.ListingGenerationHistories)
                .HasForeignKey(d => d.ApiUsageRecordId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("listing_generation_history_api_usage_record_id_fkey");

            entity.HasOne(d => d.ListingContent).WithMany(p => p.ListingGenerationHistories)
                .HasForeignKey(d => d.ListingContentId)
                .HasConstraintName("listing_generation_history_listing_content_id_fkey");
        });

        modelBuilder.Entity<ListingTag>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("listing_tags_pkey");

            entity.ToTable("listing_tags");

            entity.HasIndex(e => new { e.ListingContentId, e.VersionNumber }, "uq_listing_tags_version").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.IsUserEdited)
                .HasDefaultValue(false)
                .HasColumnName("is_user_edited");
            entity.Property(e => e.ListingContentId).HasColumnName("listing_content_id");
            entity.Property(e => e.ModifiedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("modified_at");
            entity.Property(e => e.SeoScore)
                .HasPrecision(5, 2)
                .HasColumnName("seo_score");
            entity.Property(e => e.TagCount).HasColumnName("tag_count");
            entity.Property(e => e.TagTypeDistribution)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("tag_type_distribution");
            entity.Property(e => e.VersionNumber)
                .HasDefaultValue(1)
                .HasColumnName("version_number");

            entity.HasOne(d => d.ListingContent).WithMany(p => p.ListingTags)
                .HasForeignKey(d => d.ListingContentId)
                .HasConstraintName("listing_tags_listing_content_id_fkey");
        });

        modelBuilder.Entity<ListingTagItem>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("listing_tag_items_pkey");

            entity.ToTable("listing_tag_items");

            entity.HasIndex(e => e.NormalizedValue, "idx_listing_tag_items_normalized");

            entity.HasIndex(e => new { e.ListingTagId, e.NormalizedValue }, "uq_listing_tag_no_duplicate").IsUnique();

            entity.HasIndex(e => new { e.ListingTagId, e.Position }, "uq_listing_tag_position").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.ListingTagId).HasColumnName("listing_tag_id");
            entity.Property(e => e.NormalizedValue)
                .HasMaxLength(20)
                .HasColumnName("normalized_value");
            entity.Property(e => e.Position).HasColumnName("position");
            entity.Property(e => e.Source)
                .HasMaxLength(20)
                .HasDefaultValueSql("'ai'::character varying")
                .HasColumnName("source");
            entity.Property(e => e.TagType)
                .HasMaxLength(50)
                .HasColumnName("tag_type");
            entity.Property(e => e.TagValue)
                .HasMaxLength(20)
                .HasColumnName("tag_value");

            entity.HasOne(d => d.ListingTag).WithMany(p => p.ListingTagItems)
                .HasForeignKey(d => d.ListingTagId)
                .HasConstraintName("listing_tag_items_listing_tag_id_fkey");
        });

        modelBuilder.Entity<ListingTitle>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("listing_titles_pkey");

            entity.ToTable("listing_titles");

            entity.HasIndex(e => new { e.ListingContentId, e.VersionNumber }, "uq_listing_titles_version").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AiGeneratedTitle)
                .HasMaxLength(140)
                .HasColumnName("ai_generated_title");
            entity.Property(e => e.CharacterCount).HasColumnName("character_count");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CurrentTitle)
                .HasMaxLength(140)
                .HasColumnName("current_title");
            entity.Property(e => e.IncludesPrimaryKeyword).HasColumnName("includes_primary_keyword");
            entity.Property(e => e.IsUserEdited)
                .HasDefaultValue(false)
                .HasColumnName("is_user_edited");
            entity.Property(e => e.ListingContentId).HasColumnName("listing_content_id");
            entity.Property(e => e.ModifiedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("modified_at");
            entity.Property(e => e.SeoScore)
                .HasPrecision(5, 2)
                .HasColumnName("seo_score");
            entity.Property(e => e.VersionNumber)
                .HasDefaultValue(1)
                .HasColumnName("version_number");

            entity.HasOne(d => d.ListingContent).WithMany(p => p.ListingTitles)
                .HasForeignKey(d => d.ListingContentId)
                .HasConstraintName("listing_titles_listing_content_id_fkey");
        });

        modelBuilder.Entity<MarketListingSnapshot>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("market_listing_snapshots_pkey");

            entity.ToTable("market_listing_snapshots");

            entity.HasIndex(e => new { e.Platform, e.ObservedAt, e.ExternalListingId }, "idx_market_listing_snapshot_lookup").IsDescending(false, true, false);

            entity.HasIndex(e => new { e.MatchedQuery, e.ObservedAt }, "idx_market_listing_snapshot_query")
                .IsDescending(false, true)
                .HasFilter("(matched_query IS NOT NULL)");

            entity.HasIndex(e => new { e.Platform, e.ExternalListingId, e.ObservedAt }, "ux_market_listing_snapshot_identity").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CollectedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("collected_at");
            entity.Property(e => e.Currency)
                .HasMaxLength(12)
                .HasColumnName("currency");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.ExternalListingId)
                .HasMaxLength(200)
                .HasColumnName("external_listing_id");
            entity.Property(e => e.ExternalSellerId)
                .HasMaxLength(200)
                .HasColumnName("external_seller_id");
            entity.Property(e => e.Favorites).HasColumnName("favorites");
            entity.Property(e => e.IsSynthetic)
                .HasDefaultValue(false)
                .HasColumnName("is_synthetic");
            entity.Property(e => e.MatchedQuery)
                .HasMaxLength(300)
                .HasColumnName("matched_query");
            entity.Property(e => e.ObservedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("observed_at");
            entity.Property(e => e.Platform)
                .HasMaxLength(40)
                .HasColumnName("platform");
            entity.Property(e => e.Price)
                .HasPrecision(14, 2)
                .HasColumnName("price");
            entity.Property(e => e.Quantity).HasColumnName("quantity");
            entity.Property(e => e.RagDocumentId).HasColumnName("rag_document_id");
            entity.Property(e => e.RawPayload)
                .HasColumnType("jsonb")
                .HasColumnName("raw_payload");
            entity.Property(e => e.SourceUrl).HasColumnName("source_url");
            entity.Property(e => e.Tags)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("tags");
            entity.Property(e => e.Title)
                .HasMaxLength(500)
                .HasColumnName("title");
            entity.Property(e => e.Views).HasColumnName("views");

            entity.HasOne(d => d.RagDocument).WithMany(p => p.MarketListingSnapshots)
                .HasForeignKey(d => d.RagDocumentId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("market_listing_snapshots_rag_document_id_fkey");
        });

        modelBuilder.Entity<MarketOpportunity>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("market_opportunities_pkey");

            entity.ToTable("market_opportunities");

            entity.HasIndex(e => new { e.MarketOpportunityScore, e.Confidence }, "idx_market_opportunity_rank")
                .IsDescending()
                .HasFilter("((status)::text = 'active'::text)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.Category)
                .HasMaxLength(160)
                .HasColumnName("category");
            entity.Property(e => e.Confidence)
                .HasPrecision(5, 4)
                .HasColumnName("confidence");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.FirstObservedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("first_observed_at");
            entity.Property(e => e.FormulaVersion)
                .HasMaxLength(80)
                .HasColumnName("formula_version");
            entity.Property(e => e.IsSynthetic)
                .HasDefaultValue(false)
                .HasColumnName("is_synthetic");
            entity.Property(e => e.LastObservedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("last_observed_at");
            entity.Property(e => e.MarketOpportunityScore)
                .HasPrecision(6, 2)
                .HasColumnName("market_opportunity_score");
            entity.Property(e => e.Niche)
                .HasMaxLength(200)
                .HasColumnName("niche");
            entity.Property(e => e.Platform)
                .HasMaxLength(40)
                .HasColumnName("platform");
            entity.Property(e => e.ScoreBreakdown)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("score_breakdown");
            entity.Property(e => e.Status)
                .HasMaxLength(24)
                .HasDefaultValueSql("'active'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.Summary).HasColumnName("summary");
            entity.Property(e => e.Title)
                .HasMaxLength(300)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<MarketOpportunityEvidence>(entity =>
        {
            entity.HasKey(e => new { e.OpportunityId, e.SnapshotId }).HasName("market_opportunity_evidence_pkey");

            entity.ToTable("market_opportunity_evidence");

            entity.HasIndex(e => e.SnapshotId, "idx_market_opportunity_evidence_snapshot");

            entity.Property(e => e.OpportunityId).HasColumnName("opportunity_id");
            entity.Property(e => e.SnapshotId).HasColumnName("snapshot_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.EvidenceRank)
                .HasDefaultValue(1)
                .HasColumnName("evidence_rank");
            entity.Property(e => e.EvidenceRole)
                .HasMaxLength(24)
                .HasDefaultValueSql("'supporting'::character varying")
                .HasColumnName("evidence_role");
            entity.Property(e => e.RagDocumentId).HasColumnName("rag_document_id");

            entity.HasOne(d => d.Opportunity).WithMany(p => p.MarketOpportunityEvidences)
                .HasForeignKey(d => d.OpportunityId)
                .HasConstraintName("market_opportunity_evidence_opportunity_id_fkey");

            entity.HasOne(d => d.RagDocument).WithMany(p => p.MarketOpportunityEvidences)
                .HasForeignKey(d => d.RagDocumentId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("market_opportunity_evidence_rag_document_id_fkey");

            entity.HasOne(d => d.Snapshot).WithMany(p => p.MarketOpportunityEvidences)
                .HasForeignKey(d => d.SnapshotId)
                .HasConstraintName("market_opportunity_evidence_snapshot_id_fkey");
        });

        modelBuilder.Entity<MarketQueryObservation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("market_query_observations_pkey");

            entity.ToTable("market_query_observations");

            entity.HasIndex(e => new { e.Platform, e.Query, e.ObservedOn }, "ux_market_query_observation_day").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.LimitUsed).HasColumnName("limit_used");
            entity.Property(e => e.ObservedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("observed_at");
            entity.Property(e => e.ObservedOn).HasColumnName("observed_on");
            entity.Property(e => e.Platform)
                .HasMaxLength(40)
                .HasColumnName("platform");
            entity.Property(e => e.Query)
                .HasMaxLength(300)
                .HasColumnName("query");
            entity.Property(e => e.SampleSize).HasColumnName("sample_size");
            entity.Property(e => e.SortOn)
                .HasMaxLength(40)
                .HasColumnName("sort_on");
            entity.Property(e => e.TotalResults).HasColumnName("total_results");
        });

        modelBuilder.Entity<MediaJob>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("media_jobs_pkey");

            entity.ToTable("media_jobs");

            entity.HasIndex(e => new { e.Status, e.AvailableAt, e.LeaseExpiresAt }, "idx_media_jobs_claim");

            entity.HasIndex(e => e.AvailableAt, "idx_media_jobs_generating_clips").HasFilter("((status)::text = 'generating_clips'::text)");

            entity.HasIndex(e => new { e.Status, e.LeaseExpiresAt, e.AvailableAt }, "idx_media_jobs_stream_recovery").HasFilter("((kind)::text = ANY ((ARRAY['render'::character varying, 'export_zip'::character varying])::text[]))");

            entity.HasIndex(e => new { e.WorkflowNodeRunId, e.Kind }, "uq_media_job_node_active")
                .IsUnique()
                .HasFilter("((status)::text = ANY (ARRAY[('queued'::character varying)::text, ('generating_clips'::character varying)::text, ('awaiting_render'::character varying)::text, ('leased'::character varying)::text]))");

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.Attempt)
                .HasDefaultValue(0)
                .HasColumnName("attempt");
            entity.Property(e => e.AvailableAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("available_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ErrorMessage)
                .HasMaxLength(1000)
                .HasColumnName("error_message");
            entity.Property(e => e.HeartbeatAt).HasColumnName("heartbeat_at");
            entity.Property(e => e.Kind)
                .HasMaxLength(20)
                .HasColumnName("kind");
            entity.Property(e => e.LeaseExpiresAt).HasColumnName("lease_expires_at");
            entity.Property(e => e.LeaseToken).HasColumnName("lease_token");
            entity.Property(e => e.MaximumAttempts)
                .HasDefaultValue(3)
                .HasColumnName("maximum_attempts");
            entity.Property(e => e.Payload)
                .HasColumnType("jsonb")
                .HasColumnName("payload");
            entity.Property(e => e.Progress)
                .HasDefaultValue(0)
                .HasColumnName("progress");
            entity.Property(e => e.QueueVersion)
                .HasDefaultValue(0L)
                .HasColumnName("queue_version");
            entity.Property(e => e.Stage)
                .HasMaxLength(50)
                .HasColumnName("stage");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.WorkflowNodeRunId).HasColumnName("workflow_node_run_id");
            entity.Property(e => e.WorkflowRunId).HasColumnName("workflow_run_id");

            entity.HasOne(d => d.User).WithMany(p => p.MediaJobs)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("media_jobs_user_id_fkey");

            entity.HasOne(d => d.WorkflowNodeRun).WithMany(p => p.MediaJobs)
                .HasForeignKey(d => d.WorkflowNodeRunId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("media_jobs_workflow_node_run_id_fkey");

            entity.HasOne(d => d.WorkflowRun).WithMany(p => p.MediaJobs)
                .HasForeignKey(d => d.WorkflowRunId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("media_jobs_workflow_run_id_fkey");
        });

        modelBuilder.Entity<MediaJobOutbox>(entity =>
        {
            entity.HasKey(e => e.EventId).HasName("media_job_outbox_pkey");

            entity.ToTable("media_job_outbox");

            entity.HasIndex(e => new { e.NextAttemptAt, e.AvailableAt }, "idx_media_outbox_dispatch").HasFilter("(published_at IS NULL)");

            entity.HasIndex(e => e.PublishedAt, "idx_media_outbox_published").HasFilter("(published_at IS NOT NULL)");

            entity.HasIndex(e => new { e.JobId, e.QueueVersion }, "media_job_outbox_job_id_queue_version_key").IsUnique();

            entity.Property(e => e.EventId)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("event_id");
            entity.Property(e => e.Attempts)
                .HasDefaultValue(0)
                .HasColumnName("attempts");
            entity.Property(e => e.AvailableAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("available_at");
            entity.Property(e => e.ClaimToken).HasColumnName("claim_token");
            entity.Property(e => e.ClaimUntil)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("claim_until");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("(now() AT TIME ZONE 'UTC'::text)")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.JobId).HasColumnName("job_id");
            entity.Property(e => e.Kind).HasColumnName("kind");
            entity.Property(e => e.NextAttemptAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("next_attempt_at");
            entity.Property(e => e.PublishedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("published_at");
            entity.Property(e => e.QueueVersion).HasColumnName("queue_version");

            entity.HasOne(d => d.Job).WithMany(p => p.MediaJobOutboxes)
                .HasForeignKey(d => d.JobId)
                .HasConstraintName("media_job_outbox_job_id_fkey");
        });

        modelBuilder.Entity<MockupImage>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("mockup_images_pkey");

            entity.ToTable("mockup_images");

            entity.HasIndex(e => e.DesignImageId, "idx_mockup_images_design_image_id");

            entity.HasIndex(e => e.BatchJobProductId, "idx_mockup_images_job_product");

            entity.HasIndex(e => e.ProductId, "idx_mockup_images_product_id");

            entity.HasIndex(e => e.MockupTemplateId, "idx_mockup_images_template_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ApiUsageRecordId).HasColumnName("api_usage_record_id");
            entity.Property(e => e.ApprovalStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("approval_status");
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.ApprovedRevision).HasColumnName("approved_revision");
            entity.Property(e => e.ArtworkGroupKey)
                .HasMaxLength(100)
                .HasColumnName("artwork_group_key");
            entity.Property(e => e.BackgroundColor)
                .HasMaxLength(7)
                .HasColumnName("background_color");
            entity.Property(e => e.BatchJobProductId).HasColumnName("batch_job_product_id");
            entity.Property(e => e.ContentHash)
                .HasMaxLength(64)
                .HasColumnName("content_hash");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.DesignImageId).HasColumnName("design_image_id");
            entity.Property(e => e.GarmentColor)
                .HasMaxLength(7)
                .HasColumnName("garment_color");
            entity.Property(e => e.GenerationTimeSeconds)
                .HasPrecision(10, 2)
                .HasColumnName("generation_time_seconds");
            entity.Property(e => e.IsFinal)
                .HasDefaultValue(true)
                .HasColumnName("is_final");
            entity.Property(e => e.MetadataRevision)
                .HasDefaultValue(1L)
                .HasColumnName("metadata_revision");
            entity.Property(e => e.MockupHeightPx).HasColumnName("mockup_height_px");
            entity.Property(e => e.MockupImageUrl).HasColumnName("mockup_image_url");
            entity.Property(e => e.MockupTemplateId).HasColumnName("mockup_template_id");
            entity.Property(e => e.MockupWidthPx).HasColumnName("mockup_width_px");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.Regions)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("regions");
            entity.Property(e => e.Role)
                .HasMaxLength(30)
                .HasDefaultValueSql("'Hero'::character varying")
                .HasColumnName("role");
            entity.Property(e => e.SourceType)
                .HasMaxLength(20)
                .HasDefaultValueSql("'generated'::character varying")
                .HasColumnName("source_type");
            entity.Property(e => e.StorageBytes).HasColumnName("storage_bytes");
            entity.Property(e => e.StorageKey)
                .HasMaxLength(500)
                .HasColumnName("storage_key");
            entity.Property(e => e.StorageProvider)
                .HasMaxLength(50)
                .HasDefaultValueSql("'s3'::character varying")
                .HasColumnName("storage_provider");
            entity.Property(e => e.StorageVersion)
                .HasMaxLength(40)
                .HasColumnName("storage_version");
            entity.Property(e => e.VariantKey)
                .HasMaxLength(100)
                .HasColumnName("variant_key");

            entity.HasOne(d => d.ApiUsageRecord).WithMany(p => p.MockupImages)
                .HasForeignKey(d => d.ApiUsageRecordId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("mockup_images_api_usage_record_id_fkey");

            entity.HasOne(d => d.ApprovedByNavigation).WithMany(p => p.MockupImages)
                .HasForeignKey(d => d.ApprovedBy)
                .HasConstraintName("mockup_images_approved_by_fkey");

            entity.HasOne(d => d.BatchJobProduct).WithMany(p => p.MockupImages)
                .HasForeignKey(d => d.BatchJobProductId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_mockup_images_job_product");

            entity.HasOne(d => d.DesignImage).WithMany(p => p.MockupImages)
                .HasForeignKey(d => d.DesignImageId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("mockup_images_design_image_id_fkey");

            entity.HasOne(d => d.MockupTemplate).WithMany(p => p.MockupImages)
                .HasForeignKey(d => d.MockupTemplateId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("mockup_images_mockup_template_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.MockupImages)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("mockup_images_product_id_fkey");
        });

        modelBuilder.Entity<MockupTemplate>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("mockup_templates_pkey");

            entity.ToTable("mockup_templates");

            entity.HasIndex(e => e.IsActive, "idx_mockup_templates_is_active");

            entity.HasIndex(e => e.ProductType, "idx_mockup_templates_product_type");

            entity.HasIndex(e => e.UserId, "idx_mockup_templates_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AgeGroup)
                .HasMaxLength(8)
                .HasColumnName("age_group");
            entity.Property(e => e.AiGenerated)
                .HasDefaultValue(false)
                .HasColumnName("ai_generated");
            entity.Property(e => e.AllowRecolor)
                .HasDefaultValue(false)
                .HasColumnName("allow_recolor");
            entity.Property(e => e.BackgroundRemoved)
                .HasDefaultValue(false)
                .HasColumnName("background_removed");
            entity.Property(e => e.BaseImageUrl).HasColumnName("base_image_url");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.GarmentColor)
                .HasMaxLength(7)
                .HasColumnName("garment_color");
            entity.Property(e => e.GarmentIsLight)
                .HasDefaultValue(false)
                .HasColumnName("garment_is_light");
            entity.Property(e => e.Gender)
                .HasMaxLength(8)
                .HasColumnName("gender");
            entity.Property(e => e.GroupType)
                .HasMaxLength(8)
                .HasColumnName("group_type");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsSystemTemplate)
                .HasDefaultValue(true)
                .HasColumnName("is_system_template");
            entity.Property(e => e.Kind)
                .HasMaxLength(16)
                .HasDefaultValueSql("'garment'::character varying")
                .HasColumnName("kind");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.OutputHeightPx).HasColumnName("output_height_px");
            entity.Property(e => e.OutputWidthPx).HasColumnName("output_width_px");
            entity.Property(e => e.People)
                .HasMaxLength(8)
                .HasColumnName("people");
            entity.Property(e => e.PreviewImageUrl).HasColumnName("preview_image_url");
            entity.Property(e => e.PrintAreaConfig)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("print_area_config");
            entity.Property(e => e.PrintMapsSourceUrl).HasColumnName("print_maps_source_url");
            entity.Property(e => e.PrintMapsVersion).HasColumnName("print_maps_version");
            entity.Property(e => e.ProductType)
                .HasMaxLength(50)
                .HasColumnName("product_type");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UsageCount)
                .HasDefaultValue(0)
                .HasColumnName("usage_count");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.MockupTemplates)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("mockup_templates_user_id_fkey");
        });

        modelBuilder.Entity<MockupTemplatePrintifyLink>(entity =>
        {
            entity.HasKey(e => e.MockupTemplateId).HasName("mockup_template_printify_links_pkey");

            entity.ToTable("mockup_template_printify_links");

            entity.HasIndex(e => e.BlueprintId, "idx_mockup_template_printify_links_blueprint");

            entity.Property(e => e.MockupTemplateId)
                .ValueGeneratedNever()
                .HasColumnName("mockup_template_id");
            entity.Property(e => e.BlueprintId).HasColumnName("blueprint_id");
            entity.Property(e => e.BlueprintImageUrl).HasColumnName("blueprint_image_url");
            entity.Property(e => e.BlueprintTitle).HasColumnName("blueprint_title");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DefaultSizes)
                .HasDefaultValueSql("'{}'::text[]")
                .HasColumnName("default_sizes");
            entity.Property(e => e.Embroidered)
                .HasDefaultValue(false)
                .HasColumnName("embroidered");
            entity.Property(e => e.PrintProviderId).HasColumnName("print_provider_id");
            entity.Property(e => e.PrintProviderTitle).HasColumnName("print_provider_title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasOne(d => d.MockupTemplate).WithOne(p => p.MockupTemplatePrintifyLink)
                .HasForeignKey<MockupTemplatePrintifyLink>(d => d.MockupTemplateId)
                .HasConstraintName("mockup_template_printify_links_mockup_template_id_fkey");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.MockupTemplatePrintifyLinks)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("mockup_template_printify_links_updated_by_fkey");
        });

        modelBuilder.Entity<ModerationAllowlist>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("moderation_allowlist_pkey");

            entity.ToTable("moderation_allowlist");

            entity.HasIndex(e => e.Phrase, "uq_moderation_allowlist_phrase").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.Phrase).HasColumnName("phrase");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
        });

        modelBuilder.Entity<ModerationCheck>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("moderation_checks_pkey");

            entity.ToTable("moderation_checks");

            entity.HasIndex(e => e.CreatedAt, "ix_moderation_checks_created").IsDescending();

            entity.HasIndex(e => new { e.DecidedBy, e.CreatedAt }, "ix_moderation_checks_decider").IsDescending(false, true);

            entity.HasIndex(e => new { e.SubjectType, e.SubjectId, e.CreatedAt }, "ix_moderation_checks_subject").IsDescending(false, false, true);

            entity.HasIndex(e => new { e.UserId, e.CreatedAt }, "ix_moderation_checks_user").IsDescending(false, true);

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Categories)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("categories");
            entity.Property(e => e.ContentExcerpt).HasColumnName("content_excerpt");
            entity.Property(e => e.ContentHash)
                .HasMaxLength(64)
                .IsFixedLength()
                .HasColumnName("content_hash");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DecidedBy).HasColumnName("decided_by");
            entity.Property(e => e.Decision).HasColumnName("decision");
            entity.Property(e => e.Direction).HasColumnName("direction");
            entity.Property(e => e.Feature).HasColumnName("feature");
            entity.Property(e => e.LatencyMs).HasColumnName("latency_ms");
            entity.Property(e => e.Model).HasColumnName("model");
            entity.Property(e => e.PolicyVersion).HasColumnName("policy_version");
            entity.Property(e => e.Reason).HasColumnName("reason");
            entity.Property(e => e.SubjectId).HasColumnName("subject_id");
            entity.Property(e => e.SubjectType).HasColumnName("subject_type");
            entity.Property(e => e.UserId).HasColumnName("user_id");
        });

        modelBuilder.Entity<ModerationSetting>(entity =>
        {
            entity.HasKey(e => e.Key).HasName("moderation_settings_pkey");

            entity.ToTable("moderation_settings");

            entity.Property(e => e.Key).HasColumnName("key");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.Value).HasColumnName("value");
        });

        modelBuilder.Entity<ModerationTerm>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("moderation_terms_pkey");

            entity.ToTable("moderation_terms");

            entity.HasIndex(e => e.Term, "uq_moderation_terms_term").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Category).HasColumnName("category");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.Language)
                .HasMaxLength(5)
                .HasDefaultValueSql("'en'::character varying")
                .HasColumnName("language");
            entity.Property(e => e.MatchType)
                .HasDefaultValueSql("'word'::text")
                .HasColumnName("match_type");
            entity.Property(e => e.MatchUnaccented)
                .HasDefaultValue(false)
                .HasColumnName("match_unaccented");
            entity.Property(e => e.Note).HasColumnName("note");
            entity.Property(e => e.Severity).HasColumnName("severity");
            entity.Property(e => e.Term).HasColumnName("term");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
        });

        modelBuilder.Entity<MusicTrack>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("music_tracks_pkey");

            entity.ToTable("music_tracks");

            entity.HasIndex(e => e.Genre, "idx_music_tracks_genre");

            entity.HasIndex(e => e.Mood, "idx_music_tracks_mood");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ArtistName)
                .HasMaxLength(255)
                .HasColumnName("artist_name");
            entity.Property(e => e.AudioUrl).HasColumnName("audio_url");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.DurationSeconds).HasColumnName("duration_seconds");
            entity.Property(e => e.Genre)
                .HasMaxLength(100)
                .HasColumnName("genre");
            entity.Property(e => e.IsAvailable)
                .HasDefaultValue(true)
                .HasColumnName("is_available");
            entity.Property(e => e.LicenseSource)
                .HasMaxLength(255)
                .HasColumnName("license_source");
            entity.Property(e => e.LicenseType)
                .HasMaxLength(100)
                .HasColumnName("license_type");
            entity.Property(e => e.Mood)
                .HasMaxLength(100)
                .HasColumnName("mood");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.PreviewUrl).HasColumnName("preview_url");
            entity.Property(e => e.RoyaltyFree)
                .HasDefaultValue(false)
                .HasColumnName("royalty_free");
            entity.Property(e => e.Translations)
                .HasColumnType("jsonb")
                .HasColumnName("translations");
        });

        modelBuilder.Entity<NotificationAlert>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("notification_alerts_pkey");

            entity.ToTable("notification_alerts");

            entity.HasIndex(e => e.CreatedAt, "idx_notification_alerts_created_at");

            entity.HasIndex(e => e.IsRead, "idx_notification_alerts_is_read");

            entity.HasIndex(e => e.Severity, "idx_notification_alerts_severity");

            entity.HasIndex(e => e.UserId, "idx_notification_alerts_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ActionUrl)
                .HasMaxLength(500)
                .HasColumnName("action_url");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.IsRead)
                .HasDefaultValue(false)
                .HasColumnName("is_read");
            entity.Property(e => e.Message).HasColumnName("message");
            entity.Property(e => e.ReadAt).HasColumnName("read_at");
            entity.Property(e => e.Severity)
                .HasMaxLength(50)
                .HasColumnName("severity");
            entity.Property(e => e.Title)
                .HasMaxLength(255)
                .HasColumnName("title");
            entity.Property(e => e.Type)
                .HasMaxLength(100)
                .HasColumnName("type");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.NotificationAlerts)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("notification_alerts_batch_job_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.NotificationAlerts)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("notification_alerts_user_id_fkey");
        });

        modelBuilder.Entity<NotificationDelivery>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("notification_deliveries_pkey");

            entity.ToTable("notification_deliveries");

            entity.HasIndex(e => e.DeliveryStatus, "idx_notification_deliveries_status");

            entity.HasIndex(e => new { e.NotificationAlertId, e.Channel }, "uq_notification_delivery_channel").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.Channel)
                .HasMaxLength(50)
                .HasColumnName("channel");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeliveryStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("delivery_status");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.NotificationAlertId).HasColumnName("notification_alert_id");
            entity.Property(e => e.RetryCount)
                .HasDefaultValue(0)
                .HasColumnName("retry_count");
            entity.Property(e => e.SentAt).HasColumnName("sent_at");

            entity.HasOne(d => d.NotificationAlert).WithMany(p => p.NotificationDeliveries)
                .HasForeignKey(d => d.NotificationAlertId)
                .HasConstraintName("notification_deliveries_notification_alert_id_fkey");
        });

        modelBuilder.Entity<OpportunityAnalysisRun>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("opportunity_analysis_runs_pkey");

            entity.ToTable("opportunity_analysis_runs");

            entity.HasIndex(e => new { e.SellerOpportunityId, e.RequestedAt }, "idx_opportunity_analysis_runs_seller_opportunity").IsDescending(false, true);

            entity.HasIndex(e => new { e.Status, e.RequestedAt }, "idx_opportunity_analysis_runs_status");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CompletedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("completed_at");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.InputSnapshot)
                .HasColumnType("jsonb")
                .HasColumnName("input_snapshot");
            entity.Property(e => e.Model)
                .HasMaxLength(160)
                .HasColumnName("model");
            entity.Property(e => e.OutputSnapshot)
                .HasColumnType("jsonb")
                .HasColumnName("output_snapshot");
            entity.Property(e => e.PromptVersion)
                .HasMaxLength(80)
                .HasColumnName("prompt_version");
            entity.Property(e => e.Provider)
                .HasMaxLength(80)
                .HasColumnName("provider");
            entity.Property(e => e.RequestedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("requested_at");
            entity.Property(e => e.SchemaVersion)
                .HasMaxLength(80)
                .HasColumnName("schema_version");
            entity.Property(e => e.SellerOpportunityId).HasColumnName("seller_opportunity_id");
            entity.Property(e => e.StartedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("started_at");
            entity.Property(e => e.Status)
                .HasMaxLength(24)
                .HasDefaultValueSql("'queued'::character varying")
                .HasColumnName("status");

            entity.HasOne(d => d.SellerOpportunity).WithMany(p => p.OpportunityAnalysisRuns)
                .HasForeignKey(d => d.SellerOpportunityId)
                .HasConstraintName("opportunity_analysis_runs_seller_opportunity_id_fkey");
        });

        modelBuilder.Entity<PaymentMethod>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("payment_methods_pkey");

            entity.ToTable("payment_methods");

            entity.HasIndex(e => e.UserId, "idx_payment_methods_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CardBrand)
                .HasMaxLength(50)
                .HasColumnName("card_brand");
            entity.Property(e => e.CardLast4Digits)
                .HasMaxLength(4)
                .HasColumnName("card_last_4_digits");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsDefault)
                .HasDefaultValue(false)
                .HasColumnName("is_default");
            entity.Property(e => e.PaymentType)
                .HasMaxLength(50)
                .HasColumnName("payment_type");
            entity.Property(e => e.PaypalEmailEncrypted).HasColumnName("paypal_email_encrypted");
            entity.Property(e => e.StripePaymentMethodId)
                .HasMaxLength(255)
                .HasColumnName("stripe_payment_method_id");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.PaymentMethods)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("payment_methods_user_id_fkey");
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("permissions_pkey");

            entity.ToTable("permissions");

            entity.HasIndex(e => new { e.Resource, e.Action }, "idx_permissions_resource_action");

            entity.HasIndex(e => e.Code, "permissions_code_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.Action)
                .HasMaxLength(50)
                .HasColumnName("action");
            entity.Property(e => e.Code)
                .HasMaxLength(100)
                .HasColumnName("code");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Resource)
                .HasMaxLength(100)
                .HasColumnName("resource");
        });

        modelBuilder.Entity<PlanAiReview>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("pk_plan_ai_reviews");

            entity.ToTable("plan_ai_reviews");

            entity.HasIndex(e => new { e.Status, e.GeneratedAt }, "idx_plan_ai_reviews_status_generated_at").IsDescending(false, true);

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.DroppedParts).HasColumnName("dropped_parts");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.GeneratedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("generated_at");
            entity.Property(e => e.InputJson)
                .HasColumnType("jsonb")
                .HasColumnName("input_json");
            entity.Property(e => e.InputTokens).HasColumnName("input_tokens");
            entity.Property(e => e.Model)
                .HasMaxLength(100)
                .HasColumnName("model");
            entity.Property(e => e.OutputTokens).HasColumnName("output_tokens");
            entity.Property(e => e.PeriodEnd).HasColumnName("period_end");
            entity.Property(e => e.PeriodStart).HasColumnName("period_start");
            entity.Property(e => e.RawAnswer).HasColumnName("raw_answer");
            entity.Property(e => e.ReviewJson)
                .HasColumnType("jsonb")
                .HasColumnName("review_json");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasColumnName("status");
            entity.Property(e => e.TriggeredBy).HasColumnName("triggered_by");

            entity.HasOne(d => d.TriggeredByNavigation).WithMany(p => p.PlanAiReviews)
                .HasForeignKey(d => d.TriggeredBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_plan_ai_reviews_triggered_by");
        });

        modelBuilder.Entity<PlanFeature>(entity =>
        {
            entity.HasKey(e => new { e.PlanId, e.FeatureCode }).HasName("plan_features_pkey");

            entity.ToTable("plan_features");

            entity.Property(e => e.PlanId).HasColumnName("plan_id");
            entity.Property(e => e.FeatureCode)
                .HasMaxLength(100)
                .HasColumnName("feature_code");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.IsEnabled)
                .HasDefaultValue(true)
                .HasColumnName("is_enabled");
            entity.Property(e => e.LimitValue).HasColumnName("limit_value");

            entity.HasOne(d => d.Plan).WithMany(p => p.PlanFeatures)
                .HasForeignKey(d => d.PlanId)
                .HasConstraintName("plan_features_plan_id_fkey");
        });

        modelBuilder.Entity<PlanSetting>(entity =>
        {
            entity.HasKey(e => e.Key).HasName("pk_plan_settings");

            entity.ToTable("plan_settings");

            entity.Property(e => e.Key)
                .HasMaxLength(50)
                .HasColumnName("key");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
            entity.Property(e => e.Value).HasColumnName("value");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.PlanSettings)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_plan_settings_updated_by");
        });

        modelBuilder.Entity<PrintifyColorMap>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("printify_color_map_pkey");

            entity.ToTable("printify_color_map");

            entity.HasIndex(e => new { e.Hex, e.BlueprintId }, "uq_printify_color_map_blueprint")
                .IsUnique()
                .HasFilter("(blueprint_id IS NOT NULL)");

            entity.HasIndex(e => e.Hex, "uq_printify_color_map_shared")
                .IsUnique()
                .HasFilter("(blueprint_id IS NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.BlueprintId).HasColumnName("blueprint_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Hex)
                .HasMaxLength(7)
                .IsFixedLength()
                .HasColumnName("hex");
            entity.Property(e => e.PrintifyName).HasColumnName("printify_name");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<PrintifyIntegration>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("printify_integrations_pkey");

            entity.ToTable("printify_integrations");

            entity.HasIndex(e => e.PrintifyStoreId, "idx_printify_integrations_store_id");

            entity.HasIndex(e => e.UserId, "idx_printify_integrations_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsDefault)
                .HasDefaultValue(false)
                .HasColumnName("is_default");
            entity.Property(e => e.LastSyncAt).HasColumnName("last_sync_at");
            entity.Property(e => e.PrintifyApiTokenEncrypted).HasColumnName("printify_api_token_encrypted");
            entity.Property(e => e.PrintifyStoreId)
                .HasMaxLength(255)
                .HasColumnName("printify_store_id");
            entity.Property(e => e.ShopName)
                .HasMaxLength(255)
                .HasColumnName("shop_name");
            entity.Property(e => e.ShopTitle)
                .HasMaxLength(255)
                .HasColumnName("shop_title");
            entity.Property(e => e.TotalProductsUploaded)
                .HasDefaultValue(0)
                .HasColumnName("total_products_uploaded");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.PrintifyIntegrations)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("printify_integrations_user_id_fkey");
        });

        modelBuilder.Entity<PrintifyUploadLog>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("printify_upload_logs_pkey");

            entity.ToTable("printify_upload_logs");

            entity.HasIndex(e => e.PrintifyIntegrationId, "idx_printify_upload_logs_integration_id");

            entity.HasIndex(e => e.ProductId, "idx_printify_upload_logs_product_id");

            entity.HasIndex(e => e.UploadStatus, "idx_printify_upload_logs_status");

            entity.HasIndex(e => new { e.PrintifyIntegrationId, e.IdempotencyKey }, "uq_printify_idempotency").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ApiResponse)
                .HasColumnType("jsonb")
                .HasColumnName("api_response");
            entity.Property(e => e.AttemptedAt).HasColumnName("attempted_at");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.IdempotencyKey)
                .HasMaxLength(255)
                .HasColumnName("idempotency_key");
            entity.Property(e => e.PrintifyIntegrationId).HasColumnName("printify_integration_id");
            entity.Property(e => e.PrintifyProductId)
                .HasMaxLength(255)
                .HasColumnName("printify_product_id");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.RetryCount)
                .HasDefaultValue(0)
                .HasColumnName("retry_count");
            entity.Property(e => e.SyncType)
                .HasMaxLength(50)
                .HasColumnName("sync_type");
            entity.Property(e => e.UploadPayload)
                .HasColumnType("jsonb")
                .HasColumnName("upload_payload");
            entity.Property(e => e.UploadStatus)
                .HasMaxLength(50)
                .HasColumnName("upload_status");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.PrintifyUploadLogs)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("printify_upload_logs_batch_job_id_fkey");

            entity.HasOne(d => d.PrintifyIntegration).WithMany(p => p.PrintifyUploadLogs)
                .HasForeignKey(d => d.PrintifyIntegrationId)
                .HasConstraintName("printify_upload_logs_printify_integration_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.PrintifyUploadLogs)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("printify_upload_logs_product_id_fkey");
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("products_pkey");

            entity.ToTable("products");

            entity.HasIndex(e => new { e.BatchId, e.ProcessingStatus }, "idx_products_batch_status");

            entity.HasIndex(e => e.CreatedAt, "idx_products_created_at");

            entity.HasIndex(e => e.DesignTemplateId, "idx_products_design_template_id");

            entity.HasIndex(e => e.ProcessingStatus, "idx_products_processing_status");

            entity.HasIndex(e => e.UserId, "idx_products_user_id");

            entity.HasIndex(e => new { e.BatchId, e.Id }, "uq_products_batch_id_id").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.BatchId).HasColumnName("batch_id");
            entity.Property(e => e.ColorPreference)
                .HasMaxLength(255)
                .HasColumnName("color_preference");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CustomPrompt).HasColumnName("custom_prompt");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.DesignTemplateId).HasColumnName("design_template_id");
            entity.Property(e => e.DesiredDesignText).HasColumnName("desired_design_text");
            entity.Property(e => e.InputDescription).HasColumnName("input_description");
            entity.Property(e => e.MainKeywords)
                .HasMaxLength(500)
                .HasColumnName("main_keywords");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.NicheCategory)
                .HasMaxLength(255)
                .HasColumnName("niche_category");
            entity.Property(e => e.Notes).HasColumnName("notes");
            entity.Property(e => e.ProcessingStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("processing_status");
            entity.Property(e => e.ProductType)
                .HasMaxLength(50)
                .HasColumnName("product_type");
            entity.Property(e => e.StylePreset)
                .HasMaxLength(100)
                .HasColumnName("style_preset");
            entity.Property(e => e.TargetAudience)
                .HasMaxLength(255)
                .HasColumnName("target_audience");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.DesignTemplate).WithMany(p => p.Products)
                .HasForeignKey(d => d.DesignTemplateId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("products_design_template_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.Products)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("products_user_id_fkey");

            entity.HasOne(d => d.Batch).WithMany(p => p.Products)
                .HasPrincipalKey(p => new { p.Id, p.UserId })
                .HasForeignKey(d => new { d.BatchId, d.UserId })
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_products_batch_owner");
        });

        modelBuilder.Entity<ProductMockupTemplate>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("product_mockup_templates_pkey");

            entity.ToTable("product_mockup_templates");

            entity.HasIndex(e => e.MockupTemplateId, "idx_product_mockup_templates_template_id");

            entity.HasIndex(e => new { e.ProductId, e.MockupTemplateId }, "uq_product_mockup_template").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.MockupTemplateId).HasColumnName("mockup_template_id");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.SequenceOrder)
                .HasDefaultValue(1)
                .HasColumnName("sequence_order");

            entity.HasOne(d => d.MockupTemplate).WithMany(p => p.ProductMockupTemplates)
                .HasForeignKey(d => d.MockupTemplateId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("product_mockup_templates_mockup_template_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.ProductMockupTemplates)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("product_mockup_templates_product_id_fkey");
        });

        modelBuilder.Entity<PromoVideo>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("promo_videos_pkey");

            entity.ToTable("promo_videos");

            entity.HasIndex(e => new { e.ProductId, e.Fingerprint }, "idx_promo_video_fingerprint");

            entity.HasIndex(e => e.ApprovalStatus, "idx_promo_videos_approval_status");

            entity.HasIndex(e => e.CreatedAt, "idx_promo_videos_created_at");

            entity.HasIndex(e => e.BatchJobProductId, "idx_promo_videos_job_product");

            entity.HasIndex(e => e.ProductId, "idx_promo_videos_product_id");

            entity.HasIndex(e => e.Status, "idx_promo_videos_status");

            entity.HasIndex(e => new { e.SeriesId, e.VersionNumber }, "uq_promo_video_series_version")
                .IsUnique()
                .HasFilter("(series_id IS NOT NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ApiUsageRecordId).HasColumnName("api_usage_record_id");
            entity.Property(e => e.ApprovalStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("approval_status");
            entity.Property(e => e.ApprovedAt).HasColumnName("approved_at");
            entity.Property(e => e.ApprovedBy).HasColumnName("approved_by");
            entity.Property(e => e.AspectRatio)
                .HasMaxLength(20)
                .HasColumnName("aspect_ratio");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.BatchJobProductId).HasColumnName("batch_job_product_id");
            entity.Property(e => e.ConfigSnapshot)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("config_snapshot");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.FileFormat)
                .HasMaxLength(10)
                .HasColumnName("file_format");
            entity.Property(e => e.FileSizeMb)
                .HasPrecision(10, 2)
                .HasColumnName("file_size_mb");
            entity.Property(e => e.Fingerprint)
                .HasMaxLength(64)
                .HasColumnName("fingerprint");
            entity.Property(e => e.GenerationTimeSeconds)
                .HasPrecision(10, 2)
                .HasColumnName("generation_time_seconds");
            entity.Property(e => e.IsFinal)
                .HasDefaultValue(false)
                .HasColumnName("is_final");
            entity.Property(e => e.Mode)
                .HasMaxLength(30)
                .HasDefaultValueSql("'standard'::character varying")
                .HasColumnName("mode");
            entity.Property(e => e.MusicTrackId).HasColumnName("music_track_id");
            entity.Property(e => e.PlatformTarget)
                .HasMaxLength(50)
                .HasColumnName("platform_target");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.QaResult)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("qa_result");
            entity.Property(e => e.QualityScore)
                .HasPrecision(3, 2)
                .HasColumnName("quality_score");
            entity.Property(e => e.ReviewRevision)
                .HasDefaultValue(1L)
                .HasColumnName("review_revision");
            entity.Property(e => e.SeriesId).HasColumnName("series_id");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.StorageKey)
                .HasMaxLength(500)
                .HasColumnName("storage_key");
            entity.Property(e => e.StorageProvider)
                .HasMaxLength(50)
                .HasDefaultValueSql("'s3'::character varying")
                .HasColumnName("storage_provider");
            entity.Property(e => e.StorageVersion)
                .HasMaxLength(40)
                .HasColumnName("storage_version");
            entity.Property(e => e.TemplateVersion)
                .HasDefaultValue(1)
                .HasColumnName("template_version");
            entity.Property(e => e.TextOverlayColor)
                .HasMaxLength(7)
                .HasColumnName("text_overlay_color");
            entity.Property(e => e.TextOverlayContent).HasColumnName("text_overlay_content");
            entity.Property(e => e.TextOverlayFont)
                .HasMaxLength(100)
                .HasColumnName("text_overlay_font");
            entity.Property(e => e.ThumbnailStorageKey)
                .HasMaxLength(500)
                .HasColumnName("thumbnail_storage_key");
            entity.Property(e => e.ThumbnailStorageVersion)
                .HasMaxLength(40)
                .HasColumnName("thumbnail_storage_version");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserRating).HasColumnName("user_rating");
            entity.Property(e => e.VersionNumber)
                .HasDefaultValue(1)
                .HasColumnName("version_number");
            entity.Property(e => e.VideoDurationSeconds).HasColumnName("video_duration_seconds");
            entity.Property(e => e.VideoResolution)
                .HasMaxLength(50)
                .HasColumnName("video_resolution");
            entity.Property(e => e.VideoTemplateId).HasColumnName("video_template_id");
            entity.Property(e => e.VideoUrl).HasColumnName("video_url");
            entity.Property(e => e.WorkflowRunId).HasColumnName("workflow_run_id");

            entity.HasOne(d => d.ApiUsageRecord).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.ApiUsageRecordId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("promo_videos_api_usage_record_id_fkey");

            entity.HasOne(d => d.ApprovedByNavigation).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.ApprovedBy)
                .HasConstraintName("promo_videos_approved_by_fkey");

            entity.HasOne(d => d.BatchJob).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.BatchJobId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("promo_videos_batch_job_id_fkey");

            entity.HasOne(d => d.BatchJobProduct).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.BatchJobProductId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_promo_videos_job_product");

            entity.HasOne(d => d.MusicTrack).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.MusicTrackId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("promo_videos_music_track_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("promo_videos_product_id_fkey");

            entity.HasOne(d => d.VideoTemplate).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.VideoTemplateId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("promo_videos_video_template_id_fkey");

            entity.HasOne(d => d.WorkflowRun).WithMany(p => p.PromoVideos)
                .HasForeignKey(d => d.WorkflowRunId)
                .HasConstraintName("promo_videos_workflow_run_id_fkey");
        });

        modelBuilder.Entity<PromoVideoScene>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("promo_video_scenes_pkey");

            entity.ToTable("promo_video_scenes");

            entity.HasIndex(e => e.DesignImageId, "idx_promo_video_scenes_design_image_id");

            entity.HasIndex(e => e.MockupImageId, "idx_promo_video_scenes_mockup_image_id");

            entity.HasIndex(e => new { e.PromoVideoId, e.SceneOrder }, "uq_promo_video_scene_order").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DesignImageId).HasColumnName("design_image_id");
            entity.Property(e => e.DurationSeconds)
                .HasPrecision(5, 2)
                .HasDefaultValueSql("3")
                .HasColumnName("duration_seconds");
            entity.Property(e => e.GenerationStrategy)
                .HasMaxLength(30)
                .HasDefaultValueSql("'standard'::character varying")
                .HasColumnName("generation_strategy");
            entity.Property(e => e.MockupImageId).HasColumnName("mockup_image_id");
            entity.Property(e => e.PromoVideoId).HasColumnName("promo_video_id");
            entity.Property(e => e.SceneConfig)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("scene_config");
            entity.Property(e => e.SceneOrder).HasColumnName("scene_order");
            entity.Property(e => e.SourceHash)
                .HasMaxLength(64)
                .HasColumnName("source_hash");
            entity.Property(e => e.SourceRevision).HasColumnName("source_revision");
            entity.Property(e => e.TextOverlayContent).HasColumnName("text_overlay_content");
            entity.Property(e => e.TransitionEffect)
                .HasMaxLength(50)
                .HasColumnName("transition_effect");
            entity.Property(e => e.Warnings)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("warnings");

            entity.HasOne(d => d.DesignImage).WithMany(p => p.PromoVideoScenes)
                .HasForeignKey(d => d.DesignImageId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("promo_video_scenes_design_image_id_fkey");

            entity.HasOne(d => d.MockupImage).WithMany(p => p.PromoVideoScenes)
                .HasForeignKey(d => d.MockupImageId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("promo_video_scenes_mockup_image_id_fkey");

            entity.HasOne(d => d.PromoVideo).WithMany(p => p.PromoVideoScenes)
                .HasForeignKey(d => d.PromoVideoId)
                .HasConstraintName("promo_video_scenes_promo_video_id_fkey");
        });

        modelBuilder.Entity<RagChunk>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("rag_chunks_pkey");

            entity.ToTable("rag_chunks");

            entity.HasIndex(e => new { e.DocumentId, e.ChunkIndex }, "uq_rag_chunks_document_index").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ChunkIndex).HasColumnName("chunk_index");
            entity.Property(e => e.Content).HasColumnName("content");
            entity.Property(e => e.DocumentId).HasColumnName("document_id");
            entity.Property(e => e.Metadata)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("metadata");
            entity.Property(e => e.TokenCount).HasColumnName("token_count");

            entity.HasOne(d => d.Document).WithMany(p => p.RagChunks)
                .HasForeignKey(d => d.DocumentId)
                .HasConstraintName("rag_chunks_document_id_fkey");
        });

        modelBuilder.Entity<RagDocument>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("rag_documents_pkey");

            entity.ToTable("rag_documents");

            entity.HasIndex(e => e.ContentType, "idx_rag_documents_content_type");

            entity.HasIndex(e => new { e.SourceId, e.ContentHash }, "idx_rag_documents_source_hash");

            entity.HasIndex(e => new { e.SourceId, e.Status }, "idx_rag_documents_source_status");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ContentHash)
                .HasMaxLength(128)
                .HasColumnName("content_hash");
            entity.Property(e => e.ContentType)
                .HasMaxLength(50)
                .HasDefaultValueSql("'listing'::character varying")
                .HasColumnName("content_type");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.IngestionContent)
                .HasDefaultValueSql("''::text")
                .HasColumnName("ingestion_content");
            entity.Property(e => e.IngestionError).HasColumnName("ingestion_error");
            entity.Property(e => e.IngestionMetadata)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("ingestion_metadata");
            entity.Property(e => e.Language)
                .HasMaxLength(20)
                .HasColumnName("language");
            entity.Property(e => e.SourceId)
                .HasMaxLength(200)
                .HasDefaultValueSql("''::character varying")
                .HasColumnName("source_id");
            entity.Property(e => e.SourceType)
                .HasMaxLength(100)
                .HasColumnName("source_type");
            entity.Property(e => e.SourceUrl).HasColumnName("source_url");
            entity.Property(e => e.Status)
                .HasMaxLength(30)
                .HasDefaultValueSql("'ready'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.Title)
                .HasMaxLength(500)
                .HasColumnName("title");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.Version)
                .HasMaxLength(100)
                .HasColumnName("version");
        });

        modelBuilder.Entity<RagEmbedding>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("rag_embeddings_pkey");

            entity.ToTable("rag_embeddings");

            entity.HasIndex(e => e.Embedding, "idx_rag_embeddings_embedding_cosine")
                .HasMethod("hnsw")
                .HasOperators(new[] { "vector_cosine_ops" });

            entity.HasIndex(e => new { e.ChunkId, e.EmbeddingModel }, "uq_rag_embeddings_chunk_model").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ChunkId).HasColumnName("chunk_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Embedding)
                .HasMaxLength(1536)
                .HasColumnName("embedding");
            entity.Property(e => e.EmbeddingModel)
                .HasMaxLength(200)
                .HasColumnName("embedding_model");

            entity.HasOne(d => d.Chunk).WithMany(p => p.RagEmbeddings)
                .HasForeignKey(d => d.ChunkId)
                .HasConstraintName("rag_embeddings_chunk_id_fkey");
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("roles_pkey");

            entity.ToTable("roles");

            entity.HasIndex(e => e.Code, "idx_roles_code");

            entity.HasIndex(e => e.Code, "roles_code_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsSystemRole)
                .HasDefaultValue(true)
                .HasColumnName("is_system_role");
            entity.Property(e => e.Name)
                .HasMaxLength(100)
                .HasColumnName("name");
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.HasKey(e => new { e.RoleId, e.PermissionId }).HasName("role_permissions_pkey");

            entity.ToTable("role_permissions");

            entity.HasIndex(e => e.PermissionId, "idx_role_permissions_permission_id");

            entity.Property(e => e.RoleId).HasColumnName("role_id");
            entity.Property(e => e.PermissionId).HasColumnName("permission_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");

            entity.HasOne(d => d.Permission).WithMany(p => p.RolePermissions)
                .HasForeignKey(d => d.PermissionId)
                .HasConstraintName("role_permissions_permission_id_fkey");

            entity.HasOne(d => d.Role).WithMany(p => p.RolePermissions)
                .HasForeignKey(d => d.RoleId)
                .HasConstraintName("role_permissions_role_id_fkey");
        });

        modelBuilder.Entity<SellerOpportunity>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("seller_opportunities_pkey");

            entity.ToTable("seller_opportunities");

            entity.HasIndex(e => new { e.UserId, e.FinalScore, e.LastEvaluatedAt }, "idx_seller_opportunity_rank").IsDescending(false, true, true);

            entity.HasIndex(e => new { e.UserId, e.State }, "idx_seller_opportunity_state");

            entity.HasIndex(e => new { e.UserId, e.OpportunityId }, "seller_opportunities_user_id_opportunity_id_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ActedAt)
                .HasColumnType("timestamp without time zone")
                .HasColumnName("acted_at");
            entity.Property(e => e.FinalScore)
                .HasPrecision(6, 2)
                .HasColumnName("final_score");
            entity.Property(e => e.FirstSeenAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("first_seen_at");
            entity.Property(e => e.FitBreakdown)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("fit_breakdown");
            entity.Property(e => e.FitExplanation).HasColumnName("fit_explanation");
            entity.Property(e => e.LastEvaluatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("last_evaluated_at");
            entity.Property(e => e.OpportunityId).HasColumnName("opportunity_id");
            entity.Property(e => e.Rank).HasColumnName("rank");
            entity.Property(e => e.SellerFitScore)
                .HasPrecision(6, 2)
                .HasColumnName("seller_fit_score");
            entity.Property(e => e.State)
                .HasMaxLength(24)
                .HasDefaultValueSql("'new'::character varying")
                .HasColumnName("state");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.Opportunity).WithMany(p => p.SellerOpportunities)
                .HasForeignKey(d => d.OpportunityId)
                .HasConstraintName("seller_opportunities_opportunity_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.SellerOpportunities)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("seller_opportunities_user_id_fkey");
        });

        modelBuilder.Entity<SellerResearchProfile>(entity =>
        {
            entity.HasKey(e => e.UserId).HasName("seller_research_profiles_pkey");

            entity.ToTable("seller_research_profiles");

            entity.Property(e => e.UserId)
                .ValueGeneratedNever()
                .HasColumnName("user_id");
            entity.Property(e => e.ExcludedCategories)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("excluded_categories");
            entity.Property(e => e.MaximumPrice)
                .HasPrecision(14, 2)
                .HasColumnName("maximum_price");
            entity.Property(e => e.MinimumPrice)
                .HasPrecision(14, 2)
                .HasColumnName("minimum_price");
            entity.Property(e => e.PreferredCategories)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("preferred_categories");
            entity.Property(e => e.PreferredKeywords)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("preferred_keywords");
            entity.Property(e => e.ProfileVersion)
                .HasDefaultValue(1)
                .HasColumnName("profile_version");
            entity.Property(e => e.ShopGoal).HasColumnName("shop_goal");
            entity.Property(e => e.TargetAudiences)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("target_audiences");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.User).WithOne(p => p.SellerResearchProfile)
                .HasForeignKey<SellerResearchProfile>(d => d.UserId)
                .HasConstraintName("seller_research_profiles_user_id_fkey");
        });

        modelBuilder.Entity<SeoScore>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("seo_scores_pkey");

            entity.ToTable("seo_scores");

            entity.HasIndex(e => e.OverallSeoScore, "idx_seo_scores_overall");

            entity.HasIndex(e => e.ListingContentId, "seo_scores_listing_content_id_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CalculatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("calculated_at");
            entity.Property(e => e.DescriptionScore)
                .HasPrecision(5, 2)
                .HasColumnName("description_score");
            entity.Property(e => e.ImprovementSuggestions)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("improvement_suggestions");
            entity.Property(e => e.KeywordDensity)
                .HasPrecision(5, 2)
                .HasColumnName("keyword_density");
            entity.Property(e => e.KeywordOptimizationScore)
                .HasPrecision(5, 2)
                .HasColumnName("keyword_optimization_score");
            entity.Property(e => e.ListingContentId).HasColumnName("listing_content_id");
            entity.Property(e => e.OverallSeoScore)
                .HasPrecision(5, 2)
                .HasColumnName("overall_seo_score");
            entity.Property(e => e.ScoringAlgorithmVersion)
                .HasMaxLength(20)
                .HasDefaultValueSql("'v1'::character varying")
                .HasColumnName("scoring_algorithm_version");
            entity.Property(e => e.TagRelevanceScore)
                .HasPrecision(5, 2)
                .HasColumnName("tag_relevance_score");
            entity.Property(e => e.TagsScore)
                .HasPrecision(5, 2)
                .HasColumnName("tags_score");
            entity.Property(e => e.TitleScore)
                .HasPrecision(5, 2)
                .HasColumnName("title_score");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.ListingContent).WithOne(p => p.SeoScore)
                .HasForeignKey<SeoScore>(d => d.ListingContentId)
                .HasConstraintName("seo_scores_listing_content_id_fkey");
        });

        modelBuilder.Entity<ShareHashtag>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("share_hashtags_pkey");

            entity.ToTable("share_hashtags");

            entity.HasIndex(e => new { e.SocialMediaShareId, e.Position }, "uq_share_hashtag_position").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.Hashtag)
                .HasMaxLength(100)
                .HasColumnName("hashtag");
            entity.Property(e => e.Position).HasColumnName("position");
            entity.Property(e => e.SocialMediaShareId).HasColumnName("social_media_share_id");

            entity.HasOne(d => d.SocialMediaShare).WithMany(p => p.ShareHashtags)
                .HasForeignKey(d => d.SocialMediaShareId)
                .HasConstraintName("share_hashtags_social_media_share_id_fkey");
        });

        modelBuilder.Entity<SocialMediaShare>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("social_media_shares_pkey");

            entity.ToTable("social_media_shares");

            entity.HasIndex(e => e.Platform, "idx_social_media_shares_platform");

            entity.HasIndex(e => e.ProductId, "idx_social_media_shares_product_id");

            entity.HasIndex(e => e.ShareStatus, "idx_social_media_shares_status");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.ApiResponse)
                .HasColumnType("jsonb")
                .HasColumnName("api_response");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message");
            entity.Property(e => e.ExternalPlatformUrl).HasColumnName("external_platform_url");
            entity.Property(e => e.ExternalPostId)
                .HasMaxLength(255)
                .HasColumnName("external_post_id");
            entity.Property(e => e.Platform)
                .HasMaxLength(50)
                .HasColumnName("platform");
            entity.Property(e => e.PostCaption).HasColumnName("post_caption");
            entity.Property(e => e.PostedTime).HasColumnName("posted_time");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.PromoVideoId).HasColumnName("promo_video_id");
            entity.Property(e => e.RetryCount)
                .HasDefaultValue(0)
                .HasColumnName("retry_count");
            entity.Property(e => e.ScheduledTime).HasColumnName("scheduled_time");
            entity.Property(e => e.ShareStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'pending'::character varying")
                .HasColumnName("share_status");

            entity.HasOne(d => d.Product).WithMany(p => p.SocialMediaShares)
                .HasForeignKey(d => d.ProductId)
                .HasConstraintName("social_media_shares_product_id_fkey");

            entity.HasOne(d => d.PromoVideo).WithMany(p => p.SocialMediaShares)
                .HasForeignKey(d => d.PromoVideoId)
                .HasConstraintName("social_media_shares_promo_video_id_fkey");
        });

        modelBuilder.Entity<StyleArtPreset>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("style_art_presets_pkey");

            entity.ToTable("style_art_presets");

            entity.HasIndex(e => e.IsActive, "idx_style_art_presets_is_active");

            entity.HasIndex(e => e.UserId, "idx_style_art_presets_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsSystemTemplate)
                .HasDefaultValue(true)
                .HasColumnName("is_system_template");
            entity.Property(e => e.Name)
                .HasColumnType("character varying")
                .HasColumnName("name");
            entity.Property(e => e.PreviewImageUrl).HasColumnName("preview_image_url");
            entity.Property(e => e.Recommendations)
                .HasDefaultValueSql("'[]'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("recommendations");
            entity.Property(e => e.StyleModifiers).HasColumnName("style_modifiers");
            entity.Property(e => e.Translations)
                .HasColumnType("jsonb")
                .HasColumnName("translations");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UsageCount)
                .HasDefaultValue(0)
                .HasColumnName("usage_count");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.StyleArtPresets)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("style_art_presets_user_id_fkey");
        });

        modelBuilder.Entity<Subscription>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("subscriptions_pkey");

            entity.ToTable("subscriptions");

            entity.HasIndex(e => e.CreatedAt, "idx_subscriptions_created_at");

            entity.HasIndex(e => e.RenewalDate, "idx_subscriptions_renewal_date");

            entity.HasIndex(e => e.Status, "idx_subscriptions_status");

            entity.HasIndex(e => e.UserId, "idx_subscriptions_user_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AnnualPriceUsd)
                .HasPrecision(10, 2)
                .HasColumnName("annual_price_usd");
            entity.Property(e => e.AutoRenew)
                .HasDefaultValue(true)
                .HasColumnName("auto_renew");
            entity.Property(e => e.BillingCycle)
                .HasMaxLength(50)
                .HasColumnName("billing_cycle");
            entity.Property(e => e.CancelledAt).HasColumnName("cancelled_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.MonthlyPriceUsd)
                .HasPrecision(10, 2)
                .HasColumnName("monthly_price_usd");
            entity.Property(e => e.PlanId).HasColumnName("plan_id");
            entity.Property(e => e.RenewalDate).HasColumnName("renewal_date");
            entity.Property(e => e.ScheduledPlanEffectiveDate).HasColumnName("scheduled_plan_effective_date");
            entity.Property(e => e.ScheduledPlanId).HasColumnName("scheduled_plan_id");
            entity.Property(e => e.StartDate).HasColumnName("start_date");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValueSql("'active'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.TrialEndsAt).HasColumnName("trial_ends_at");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.Plan).WithMany(p => p.SubscriptionPlans)
                .HasForeignKey(d => d.PlanId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("subscriptions_plan_id_fkey");

            entity.HasOne(d => d.ScheduledPlan).WithMany(p => p.SubscriptionScheduledPlans)
                .HasForeignKey(d => d.ScheduledPlanId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("subscriptions_scheduled_plan_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.Subscriptions)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("subscriptions_user_id_fkey");
        });

        modelBuilder.Entity<SubscriptionFeatureGrant>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("pk_subscription_feature_grants");

            entity.ToTable("subscription_feature_grants");

            entity.HasIndex(e => e.ExpiresOn, "idx_subscription_feature_grants_expires_on");

            entity.HasIndex(e => new { e.PlanId, e.FeatureCode }, "idx_subscription_feature_grants_plan_feature");

            entity.HasIndex(e => new { e.SubscriptionId, e.FeatureCode }, "uq_subscription_feature_grants_subscription_feature").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.CreatedBy).HasColumnName("created_by");
            entity.Property(e => e.ExpiresOn).HasColumnName("expires_on");
            entity.Property(e => e.FeatureCode)
                .HasMaxLength(100)
                .HasColumnName("feature_code");
            entity.Property(e => e.IsEnabled).HasColumnName("is_enabled");
            entity.Property(e => e.LimitValue).HasColumnName("limit_value");
            entity.Property(e => e.PlanId).HasColumnName("plan_id");
            entity.Property(e => e.Reason)
                .HasMaxLength(30)
                .HasColumnName("reason");
            entity.Property(e => e.SubscriptionId).HasColumnName("subscription_id");

            entity.HasOne(d => d.CreatedByNavigation).WithMany(p => p.SubscriptionFeatureGrants)
                .HasForeignKey(d => d.CreatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_subscription_feature_grants_created_by");

            entity.HasOne(d => d.FeatureCodeNavigation).WithMany(p => p.SubscriptionFeatureGrants)
                .HasForeignKey(d => d.FeatureCode)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("fk_subscription_feature_grants_feature");

            entity.HasOne(d => d.Plan).WithMany(p => p.SubscriptionFeatureGrants)
                .HasForeignKey(d => d.PlanId)
                .HasConstraintName("fk_subscription_feature_grants_plan");

            entity.HasOne(d => d.Subscription).WithMany(p => p.SubscriptionFeatureGrants)
                .HasForeignKey(d => d.SubscriptionId)
                .HasConstraintName("fk_subscription_feature_grants_subscription");
        });

        modelBuilder.Entity<SubscriptionPlan>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("subscription_plans_pkey");

            entity.ToTable("subscription_plans");

            entity.HasIndex(e => e.IsActive, "idx_subscription_plans_is_active");

            entity.HasIndex(e => e.Tier, "idx_subscription_plans_tier");

            entity.HasIndex(e => e.Tier, "subscription_plans_tier_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AnnualPriceUsd)
                .HasPrecision(10, 2)
                .HasColumnName("annual_price_usd");
            entity.Property(e => e.ApiCallQuota)
                .HasDefaultValue(10000)
                .HasColumnName("api_call_quota");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.CustomApiKeysAllowed)
                .HasDefaultValue(false)
                .HasColumnName("custom_api_keys_allowed");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.ImageGenerationQuota)
                .HasDefaultValue(500)
                .HasColumnName("image_generation_quota");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.MaxBatchSize)
                .HasDefaultValue(100)
                .HasColumnName("max_batch_size");
            entity.Property(e => e.MaxConcurrentJobs)
                .HasDefaultValue(1)
                .HasColumnName("max_concurrent_jobs");
            entity.Property(e => e.MaxProductsPerMonth)
                .HasDefaultValue(1000)
                .HasColumnName("max_products_per_month");
            entity.Property(e => e.MonthlyPriceUsd)
                .HasPrecision(10, 2)
                .HasColumnName("monthly_price_usd");
            entity.Property(e => e.Name)
                .HasMaxLength(100)
                .HasColumnName("name");
            entity.Property(e => e.PrioritySupport)
                .HasDefaultValue(false)
                .HasColumnName("priority_support");
            entity.Property(e => e.SortOrder)
                .HasDefaultValue(0)
                .HasColumnName("sort_order");
            entity.Property(e => e.StorageQuotaGb)
                .HasPrecision(10, 2)
                .HasDefaultValueSql("100")
                .HasColumnName("storage_quota_gb");
            entity.Property(e => e.Tier)
                .HasMaxLength(50)
                .HasColumnName("tier");
            entity.Property(e => e.Translations)
                .HasColumnType("jsonb")
                .HasColumnName("translations");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.VideoGenerationQuota)
                .HasDefaultValue(50)
                .HasColumnName("video_generation_quota");
        });

        modelBuilder.Entity<SupportTicket>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("support_tickets_pkey");

            entity.ToTable("support_tickets");

            entity.HasIndex(e => e.AssignedTo, "idx_support_tickets_assigned_to");

            entity.HasIndex(e => e.CreatedAt, "idx_support_tickets_created_at");

            entity.HasIndex(e => e.Priority, "idx_support_tickets_priority");

            entity.HasIndex(e => e.Status, "idx_support_tickets_status");

            entity.HasIndex(e => e.UserId, "idx_support_tickets_user_id");

            entity.HasIndex(e => e.TicketNumber, "support_tickets_ticket_number_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AssignedTo).HasColumnName("assigned_to");
            entity.Property(e => e.Category)
                .HasMaxLength(100)
                .HasColumnName("category");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.Priority)
                .HasMaxLength(50)
                .HasDefaultValueSql("'normal'::character varying")
                .HasColumnName("priority");
            entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");
            entity.Property(e => e.SatisfactionRating).HasColumnName("satisfaction_rating");
            entity.Property(e => e.Status)
                .HasMaxLength(50)
                .HasDefaultValueSql("'open'::character varying")
                .HasColumnName("status");
            entity.Property(e => e.Subject)
                .HasMaxLength(255)
                .HasColumnName("subject");
            entity.Property(e => e.TicketNumber)
                .HasMaxLength(50)
                .HasColumnName("ticket_number");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.AssignedToNavigation).WithMany(p => p.SupportTicketAssignedToNavigations)
                .HasForeignKey(d => d.AssignedTo)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("support_tickets_assigned_to_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.SupportTicketUsers)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("support_tickets_user_id_fkey");
        });

        modelBuilder.Entity<SystemAiClipReservation>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("system_ai_clip_reservations_pkey");

            entity.ToTable("system_ai_clip_reservations");

            entity.HasIndex(e => new { e.UserId, e.ReservedAt }, "idx_system_ai_clip_reservations_user_reserved");

            entity.HasIndex(e => new { e.UserId, e.Kind, e.ReservedAt }, "idx_system_ai_reservations_user_kind_reserved");

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.Kind)
                .HasDefaultValueSql("'clip'::text")
                .HasColumnName("kind");
            entity.Property(e => e.ReservedAt).HasColumnName("reserved_at");
            entity.Property(e => e.Units)
                .HasDefaultValue(1)
                .HasColumnName("units");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.SystemAiClipReservations)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("system_ai_clip_reservations_user_id_fkey");
        });

        modelBuilder.Entity<SystemApiKey>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("system_api_keys_pkey");

            entity.ToTable("system_api_keys");

            entity.HasIndex(e => new { e.Provider, e.KeyId }, "ux_system_api_keys_provider_key_id")
                .IsUnique()
                .HasFilter("(deleted_at IS NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.KeyId)
                .HasMaxLength(12)
                .HasColumnName("key_id");
            entity.Property(e => e.KeyLast4)
                .HasMaxLength(4)
                .HasColumnName("key_last4");
            entity.Property(e => e.KeyValueEncrypted).HasColumnName("key_value_encrypted");
            entity.Property(e => e.Label)
                .HasMaxLength(100)
                .HasColumnName("label");
            entity.Property(e => e.LastCheckSucceeded).HasColumnName("last_check_succeeded");
            entity.Property(e => e.LastCheckedAt).HasColumnName("last_checked_at");
            entity.Property(e => e.Provider).HasColumnName("provider");
            entity.Property(e => e.SortOrder)
                .HasDefaultValue(0)
                .HasColumnName("sort_order");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasOne(d => d.ProviderNavigation).WithMany(p => p.SystemApiKeys)
                .HasForeignKey(d => d.Provider)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("system_api_keys_provider_fkey");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.SystemApiKeys)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("system_api_keys_updated_by_fkey");
        });

        modelBuilder.Entity<SystemApiKeyProvider>(entity =>
        {
            entity.HasKey(e => e.Provider).HasName("system_api_key_providers_pkey");

            entity.ToTable("system_api_key_providers");

            entity.Property(e => e.Provider).HasColumnName("provider");
            entity.Property(e => e.DailyLimitPerKey).HasColumnName("daily_limit_per_key");
            entity.Property(e => e.MaxConcurrentPerKey).HasColumnName("max_concurrent_per_key");
            entity.Property(e => e.Strategy)
                .HasMaxLength(10)
                .HasDefaultValueSql("'fill'::character varying")
                .HasColumnName("strategy");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.SystemApiKeyProviders)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("system_api_key_providers_updated_by_fkey");
        });

        modelBuilder.Entity<SystemApiKeyRing>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("system_api_key_ring_pkey");

            entity.ToTable("system_api_key_ring");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.FriendlyName).HasColumnName("friendly_name");
            entity.Property(e => e.Xml).HasColumnName("xml");
        });

        modelBuilder.Entity<TestReportRun>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("pk_test_report_runs");

            entity.ToTable("test_report_runs");

            entity.HasIndex(e => e.RunId, "uq_test_report_runs_run_id").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("gen_random_uuid()")
                .HasColumnName("id");
            entity.Property(e => e.Branch)
                .HasMaxLength(255)
                .HasColumnName("branch");
            entity.Property(e => e.CommitSha)
                .HasMaxLength(64)
                .HasColumnName("commit_sha");
            entity.Property(e => e.CreatedAtUtc)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at_utc");
            entity.Property(e => e.DurationMs)
                .HasDefaultValue(0L)
                .HasColumnName("duration_ms");
            entity.Property(e => e.FailedTests)
                .HasDefaultValue(0)
                .HasColumnName("failed_tests");
            entity.Property(e => e.FailureSummary).HasColumnName("failure_summary");
            entity.Property(e => e.FileCount)
                .HasDefaultValue(0)
                .HasColumnName("file_count");
            entity.Property(e => e.FinishedAtUtc).HasColumnName("finished_at_utc");
            entity.Property(e => e.FlakyTests)
                .HasDefaultValue(0)
                .HasColumnName("flaky_tests");
            entity.Property(e => e.KnownIssueTests)
                .HasDefaultValue(0)
                .HasColumnName("known_issue_tests");
            entity.Property(e => e.PassedTests)
                .HasDefaultValue(0)
                .HasColumnName("passed_tests");
            entity.Property(e => e.Report)
                .HasColumnType("jsonb")
                .HasColumnName("report");
            entity.Property(e => e.RunId)
                .HasMaxLength(64)
                .HasColumnName("run_id");
            entity.Property(e => e.SkippedTests)
                .HasDefaultValue(0)
                .HasColumnName("skipped_tests");
            entity.Property(e => e.StartedAtUtc).HasColumnName("started_at_utc");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .HasColumnName("status");
            entity.Property(e => e.SuiteCount)
                .HasDefaultValue(0)
                .HasColumnName("suite_count");
            entity.Property(e => e.TotalTests)
                .HasDefaultValue(0)
                .HasColumnName("total_tests");
            entity.Property(e => e.TriggeredBy)
                .HasMaxLength(320)
                .HasColumnName("triggered_by");
            entity.Property(e => e.UnexpectedFailedTests)
                .HasDefaultValue(0)
                .HasColumnName("unexpected_failed_tests");
        });

        modelBuilder.Entity<TicketAttachment>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ticket_attachments_pkey");

            entity.ToTable("ticket_attachments");

            entity.HasIndex(e => e.TicketReplyId, "idx_ticket_attachments_reply_id");

            entity.HasIndex(e => e.SupportTicketId, "idx_ticket_attachments_ticket_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.FileName)
                .HasMaxLength(255)
                .HasColumnName("file_name");
            entity.Property(e => e.FileSizeMb)
                .HasPrecision(10, 2)
                .HasColumnName("file_size_mb");
            entity.Property(e => e.FileUrl).HasColumnName("file_url");
            entity.Property(e => e.MimeType)
                .HasMaxLength(100)
                .HasColumnName("mime_type");
            entity.Property(e => e.SupportTicketId).HasColumnName("support_ticket_id");
            entity.Property(e => e.TicketReplyId).HasColumnName("ticket_reply_id");
            entity.Property(e => e.UploadedBy).HasColumnName("uploaded_by");

            entity.HasOne(d => d.SupportTicket).WithMany(p => p.TicketAttachments)
                .HasForeignKey(d => d.SupportTicketId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("ticket_attachments_support_ticket_id_fkey");

            entity.HasOne(d => d.TicketReply).WithMany(p => p.TicketAttachments)
                .HasForeignKey(d => d.TicketReplyId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("ticket_attachments_ticket_reply_id_fkey");

            entity.HasOne(d => d.UploadedByNavigation).WithMany(p => p.TicketAttachments)
                .HasForeignKey(d => d.UploadedBy)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("ticket_attachments_uploaded_by_fkey");
        });

        modelBuilder.Entity<TicketReply>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("ticket_replies_pkey");

            entity.ToTable("ticket_replies");

            entity.HasIndex(e => e.AuthorId, "idx_ticket_replies_author_id");

            entity.HasIndex(e => e.SupportTicketId, "idx_ticket_replies_support_ticket_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AuthorId).HasColumnName("author_id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.IsInternalNote)
                .HasDefaultValue(false)
                .HasColumnName("is_internal_note");
            entity.Property(e => e.ReplyText).HasColumnName("reply_text");
            entity.Property(e => e.SupportTicketId).HasColumnName("support_ticket_id");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.Author).WithMany(p => p.TicketReplies)
                .HasForeignKey(d => d.AuthorId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("ticket_replies_author_id_fkey");

            entity.HasOne(d => d.SupportTicket).WithMany(p => p.TicketReplies)
                .HasForeignKey(d => d.SupportTicketId)
                .HasConstraintName("ticket_replies_support_ticket_id_fkey");
        });

        modelBuilder.Entity<TranslationEntry>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("translation_entries_pkey");

            entity.ToTable("translation_entries");

            entity.HasIndex(e => new { e.SourceLocale, e.TargetLocale }, "idx_translation_entries_locale");

            entity.HasIndex(e => new { e.SourceHash, e.SourceLocale, e.TargetLocale, e.Provider }, "translation_entries_lookup_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("created_at");
            entity.Property(e => e.Provider)
                .HasMaxLength(40)
                .HasColumnName("provider");
            entity.Property(e => e.SourceHash)
                .HasMaxLength(64)
                .HasColumnName("source_hash");
            entity.Property(e => e.SourceLocale)
                .HasMaxLength(10)
                .HasColumnName("source_locale");
            entity.Property(e => e.SourceText).HasColumnName("source_text");
            entity.Property(e => e.TargetLocale)
                .HasMaxLength(10)
                .HasColumnName("target_locale");
            entity.Property(e => e.TranslatedText).HasColumnName("translated_text");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnType("timestamp without time zone")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<UsageAllowance>(entity =>
        {
            entity.HasKey(e => new { e.Scope, e.Code }).HasName("pk_usage_allowances");

            entity.ToTable("usage_allowances");

            entity.Property(e => e.Scope)
                .HasMaxLength(10)
                .HasColumnName("scope");
            entity.Property(e => e.Code)
                .HasMaxLength(30)
                .HasColumnName("code");
            entity.Property(e => e.LimitValue).HasColumnName("limit_value");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");

            entity.HasOne(d => d.UpdatedByNavigation).WithMany(p => p.UsageAllowances)
                .HasForeignKey(d => d.UpdatedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("fk_usage_allowances_updated_by");
        });

        modelBuilder.Entity<UsageStatistic>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("usage_statistics_pkey");

            entity.ToTable("usage_statistics");

            entity.HasIndex(e => e.UserId, "idx_usage_statistics_user_id");

            entity.HasIndex(e => new { e.UserId, e.BillingPeriodStart, e.BillingPeriodEnd }, "uq_usage_statistics_period").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AverageProcessingTimeSeconds)
                .HasPrecision(10, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("average_processing_time_seconds");
            entity.Property(e => e.BatchJobsCompleted)
                .HasDefaultValue(0)
                .HasColumnName("batch_jobs_completed");
            entity.Property(e => e.BillingPeriodEnd).HasColumnName("billing_period_end");
            entity.Property(e => e.BillingPeriodStart).HasColumnName("billing_period_start");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.ImagesGenerated)
                .HasDefaultValue(0)
                .HasColumnName("images_generated");
            entity.Property(e => e.ListingsExported)
                .HasDefaultValue(0)
                .HasColumnName("listings_exported");
            entity.Property(e => e.StorageUsedGb)
                .HasPrecision(10, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("storage_used_gb");
            entity.Property(e => e.TotalApiCalls)
                .HasDefaultValue(0)
                .HasColumnName("total_api_calls");
            entity.Property(e => e.TotalApiCostUsd)
                .HasPrecision(12, 6)
                .HasDefaultValueSql("0")
                .HasColumnName("total_api_cost_usd");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.VideosCreated)
                .HasDefaultValue(0)
                .HasColumnName("videos_created");

            entity.HasOne(d => d.User).WithMany(p => p.UsageStatistics)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("usage_statistics_user_id_fkey");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("users_pkey");

            entity.ToTable("users");

            entity.HasIndex(e => e.AccountStatus, "idx_users_account_status");

            entity.HasIndex(e => e.DeletedAt, "idx_users_deleted_at");

            entity.HasIndex(e => e.Email, "idx_users_email");

            entity.HasIndex(e => e.OauthGoogleId, "idx_users_oauth_google_id");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AccountStatus)
                .HasMaxLength(50)
                .HasDefaultValueSql("'active'::character varying")
                .HasColumnName("account_status");
            entity.Property(e => e.AvatarUrl).HasColumnName("avatar_url");
            entity.Property(e => e.Birthday).HasColumnName("birthday");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Email)
                .HasMaxLength(255)
                .HasColumnName("email");
            entity.Property(e => e.EmailVerified)
                .HasDefaultValue(false)
                .HasColumnName("email_verified");
            entity.Property(e => e.EmailVerifiedAt).HasColumnName("email_verified_at");
            entity.Property(e => e.FullName)
                .HasMaxLength(255)
                .HasColumnName("full_name");
            entity.Property(e => e.LastLoginAt).HasColumnName("last_login_at");
            entity.Property(e => e.OauthGoogleId)
                .HasMaxLength(255)
                .HasColumnName("oauth_google_id");
            entity.Property(e => e.OauthProvider)
                .HasMaxLength(50)
                .HasColumnName("oauth_provider");
            entity.Property(e => e.PasswordHash)
                .HasMaxLength(255)
                .HasColumnName("password_hash");
            entity.Property(e => e.SuspendedUntil).HasColumnName("suspended_until");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<UserOnboardingProgress>(entity =>
        {
            entity.HasKey(e => e.UserId).HasName("user_onboarding_progress_pkey");

            entity.ToTable("user_onboarding_progress");

            entity.Property(e => e.UserId)
                .ValueGeneratedNever()
                .HasColumnName("user_id");
            entity.Property(e => e.ChecklistDismissed)
                .HasDefaultValue(false)
                .HasColumnName("checklist_dismissed");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.GuideProgress)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("guide_progress");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");

            entity.HasOne(d => d.User).WithOne(p => p.UserOnboardingProgress)
                .HasForeignKey<UserOnboardingProgress>(d => d.UserId)
                .HasConstraintName("user_onboarding_progress_user_id_fkey");
        });

        modelBuilder.Entity<UserProfile>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("user_profiles_pkey");

            entity.ToTable("user_profiles");

            entity.HasIndex(e => e.UserId, "idx_user_profiles_user_id");

            entity.HasIndex(e => e.UserId, "user_profiles_user_id_key").IsUnique();

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.Language)
                .HasMaxLength(10)
                .HasDefaultValueSql("'en'::character varying")
                .HasColumnName("language");
            entity.Property(e => e.NewsletterSubscribed)
                .HasDefaultValue(false)
                .HasColumnName("newsletter_subscribed");
            entity.Property(e => e.NotificationEmailEnabled)
                .HasDefaultValue(true)
                .HasColumnName("notification_email_enabled");
            entity.Property(e => e.ProfileCompletionPercentage)
                .HasPrecision(5, 2)
                .HasDefaultValueSql("0")
                .HasColumnName("profile_completion_percentage");
            entity.Property(e => e.ShopDescription).HasColumnName("shop_description");
            entity.Property(e => e.ShopName)
                .HasMaxLength(255)
                .HasColumnName("shop_name");
            entity.Property(e => e.ThemePreference)
                .HasMaxLength(50)
                .HasDefaultValueSql("'light'::character varying")
                .HasColumnName("theme_preference");
            entity.Property(e => e.Timezone)
                .HasMaxLength(50)
                .HasDefaultValueSql("'UTC'::character varying")
                .HasColumnName("timezone");
            entity.Property(e => e.TwoFactorEnabled)
                .HasDefaultValue(false)
                .HasColumnName("two_factor_enabled");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithOne(p => p.UserProfile)
                .HasForeignKey<UserProfile>(d => d.UserId)
                .HasConstraintName("user_profiles_user_id_fkey");
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.HasKey(e => new { e.UserId, e.RoleId }).HasName("user_roles_pkey");

            entity.ToTable("user_roles");

            entity.HasIndex(e => e.RoleId, "idx_user_roles_role_id");

            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.RoleId).HasColumnName("role_id");
            entity.Property(e => e.GrantedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("granted_at");
            entity.Property(e => e.GrantedBy).HasColumnName("granted_by");
            entity.Property(e => e.RevokedAt).HasColumnName("revoked_at");

            entity.HasOne(d => d.GrantedByNavigation).WithMany(p => p.UserRoleGrantedByNavigations)
                .HasForeignKey(d => d.GrantedBy)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("user_roles_granted_by_fkey");

            entity.HasOne(d => d.Role).WithMany(p => p.UserRoles)
                .HasForeignKey(d => d.RoleId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("user_roles_role_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.UserRoleUsers)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("user_roles_user_id_fkey");
        });

        modelBuilder.Entity<VideoTemplate>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("video_templates_pkey");

            entity.ToTable("video_templates");

            entity.HasIndex(e => e.Platform, "idx_video_templates_platform");

            entity.HasIndex(e => e.Type, "idx_video_templates_type");

            entity.HasIndex(e => new { e.Code, e.TemplateVersion }, "uq_video_template_code_version")
                .IsUnique()
                .HasFilter("(code IS NOT NULL)");

            entity.Property(e => e.Id)
                .HasDefaultValueSql("uuid_generate_v4()")
                .HasColumnName("id");
            entity.Property(e => e.AspectRatio)
                .HasMaxLength(20)
                .HasColumnName("aspect_ratio");
            entity.Property(e => e.Code)
                .HasMaxLength(50)
                .HasColumnName("code");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("created_at");
            entity.Property(e => e.DurationSeconds).HasColumnName("duration_seconds");
            entity.Property(e => e.EffectsConfig)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("effects_config");
            entity.Property(e => e.IsActive)
                .HasDefaultValue(true)
                .HasColumnName("is_active");
            entity.Property(e => e.IsSystemTemplate)
                .HasDefaultValue(true)
                .HasColumnName("is_system_template");
            entity.Property(e => e.Name)
                .HasMaxLength(255)
                .HasColumnName("name");
            entity.Property(e => e.Platform)
                .HasMaxLength(50)
                .HasColumnName("platform");
            entity.Property(e => e.PreviewVideoUrl).HasColumnName("preview_video_url");
            entity.Property(e => e.Resolution)
                .HasMaxLength(50)
                .HasColumnName("resolution");
            entity.Property(e => e.TemplateVersion)
                .HasDefaultValue(1)
                .HasColumnName("template_version");
            entity.Property(e => e.Translations)
                .HasColumnType("jsonb")
                .HasColumnName("translations");
            entity.Property(e => e.Type)
                .HasMaxLength(100)
                .HasColumnName("type");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("CURRENT_TIMESTAMP")
                .HasColumnName("updated_at");
        });

        modelBuilder.Entity<Workflow>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("workflows_pkey");

            entity.ToTable("workflows");

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.Definition)
                .HasColumnType("jsonb")
                .HasColumnName("definition");
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.Description)
                .HasMaxLength(500)
                .HasDefaultValueSql("''::character varying")
                .HasColumnName("description");
            entity.Property(e => e.Name)
                .HasMaxLength(120)
                .HasColumnName("name");
            entity.Property(e => e.Revision)
                .HasDefaultValue(1L)
                .HasColumnName("revision");
            entity.Property(e => e.SchemaVersion)
                .HasDefaultValue(2)
                .HasColumnName("schema_version");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");

            entity.HasOne(d => d.User).WithMany(p => p.Workflows)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflows_user_id_fkey");
        });

        modelBuilder.Entity<WorkflowNodeAttempt>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("workflow_node_attempts_pkey");

            entity.ToTable("workflow_node_attempts");

            entity.HasIndex(e => new { e.WorkflowNodeRunId, e.AttemptNumber }, "workflow_node_attempts_workflow_node_run_id_attempt_number_key").IsUnique();

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.AttemptNumber).HasColumnName("attempt_number");
            entity.Property(e => e.ErrorCode).HasColumnName("error_code");
            entity.Property(e => e.ErrorSummary).HasColumnName("error_summary");
            entity.Property(e => e.FailureStage).HasColumnName("failure_stage");
            entity.Property(e => e.FinishedAt).HasColumnName("finished_at");
            entity.Property(e => e.RequestedAt).HasColumnName("requested_at");
            entity.Property(e => e.StartedAt).HasColumnName("started_at");
            entity.Property(e => e.Status).HasColumnName("status");
            entity.Property(e => e.Trigger).HasColumnName("trigger");
            entity.Property(e => e.WorkflowNodeRunId).HasColumnName("workflow_node_run_id");

            entity.HasOne(d => d.WorkflowNodeRun).WithMany(p => p.WorkflowNodeAttempts)
                .HasForeignKey(d => d.WorkflowNodeRunId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflow_node_attempts_workflow_node_run_id_fkey");
        });

        modelBuilder.Entity<WorkflowNodeRun>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("workflow_node_runs_pkey");

            entity.ToTable("workflow_node_runs");

            entity.HasIndex(e => new { e.WorkflowRunId, e.NodeId }, "workflow_node_runs_workflow_run_id_node_id_key").IsUnique();

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.Attempt)
                .HasDefaultValue(1)
                .HasColumnName("attempt");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.ErrorMessage)
                .HasMaxLength(1000)
                .HasColumnName("error_message");
            entity.Property(e => e.InputSnapshot)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("input_snapshot");
            entity.Property(e => e.NodeId)
                .HasMaxLength(100)
                .HasColumnName("node_id");
            entity.Property(e => e.NodeType)
                .HasMaxLength(50)
                .HasColumnName("node_type");
            entity.Property(e => e.OutputSnapshot)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("output_snapshot");
            entity.Property(e => e.Progress)
                .HasDefaultValue(0)
                .HasColumnName("progress");
            entity.Property(e => e.Stage)
                .HasMaxLength(50)
                .HasColumnName("stage");
            entity.Property(e => e.Status)
                .HasMaxLength(40)
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.WorkflowRunId).HasColumnName("workflow_run_id");

            entity.HasOne(d => d.WorkflowRun).WithMany(p => p.WorkflowNodeRuns)
                .HasForeignKey(d => d.WorkflowRunId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflow_node_runs_workflow_run_id_fkey");
        });

        modelBuilder.Entity<WorkflowRun>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("workflow_runs_pkey");

            entity.ToTable("workflow_runs");

            entity.HasIndex(e => new { e.FirstCompletedAt, e.Id }, "idx_workflow_runs_first_completed_at").HasFilter("(first_completed_at IS NOT NULL)");

            entity.HasIndex(e => e.CreatedAt, "idx_workflow_runs_group_queue").HasFilter("(((status)::text = 'queued'::text) AND (run_group_id IS NOT NULL))");

            entity.HasIndex(e => new { e.UserId, e.WorkflowId, e.CreatedAt }, "idx_workflow_runs_owner_workflow").IsDescending(false, false, true);

            entity.HasIndex(e => new { e.UserId, e.RequestHash }, "idx_workflow_runs_request_hash");

            entity.HasIndex(e => e.RunGroupId, "idx_workflow_runs_run_group").HasFilter("(run_group_id IS NOT NULL)");

            entity.HasIndex(e => new { e.UserId, e.WorkflowId, e.CreatedAt }, "idx_workflow_runs_video_batch_history")
                .IsDescending(false, false, true)
                .HasFilter("(definition_snapshot ? 'videoBatch'::text)");

            entity.HasIndex(e => new { e.UserId, e.IdempotencyKey }, "workflow_runs_user_id_idempotency_key_key").IsUnique();

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.ArtworkGroupKey)
                .HasMaxLength(100)
                .HasColumnName("artwork_group_key");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DefinitionSnapshot)
                .HasColumnType("jsonb")
                .HasColumnName("definition_snapshot");
            entity.Property(e => e.ErrorMessage)
                .HasMaxLength(1000)
                .HasColumnName("error_message");
            entity.Property(e => e.FirstCompletedAt).HasColumnName("first_completed_at");
            entity.Property(e => e.FirstStartedAt).HasColumnName("first_started_at");
            entity.Property(e => e.IdempotencyKey)
                .HasMaxLength(100)
                .HasColumnName("idempotency_key");
            entity.Property(e => e.ParentRunId).HasColumnName("parent_run_id");
            entity.Property(e => e.ProductId).HasColumnName("product_id");
            entity.Property(e => e.RequestHash)
                .HasMaxLength(64)
                .HasColumnName("request_hash");
            entity.Property(e => e.Revision)
                .HasDefaultValue(1L)
                .HasColumnName("revision");
            entity.Property(e => e.RunGroupId).HasColumnName("run_group_id");
            entity.Property(e => e.Status)
                .HasMaxLength(40)
                .HasColumnName("status");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.WorkflowId).HasColumnName("workflow_id");
            entity.Property(e => e.WorkflowRevision).HasColumnName("workflow_revision");

            entity.HasOne(d => d.ParentRun).WithMany(p => p.InverseParentRun)
                .HasForeignKey(d => d.ParentRunId)
                .HasConstraintName("workflow_runs_parent_run_id_fkey");

            entity.HasOne(d => d.Product).WithMany(p => p.WorkflowRuns)
                .HasForeignKey(d => d.ProductId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflow_runs_product_id_fkey");

            entity.HasOne(d => d.RunGroup).WithMany(p => p.WorkflowRuns)
                .HasForeignKey(d => d.RunGroupId)
                .HasConstraintName("workflow_runs_run_group_id_fkey");

            entity.HasOne(d => d.User).WithMany(p => p.WorkflowRuns)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflow_runs_user_id_fkey");

            entity.HasOne(d => d.Workflow).WithMany(p => p.WorkflowRuns)
                .HasForeignKey(d => d.WorkflowId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflow_runs_workflow_id_fkey");
        });

        modelBuilder.Entity<WorkflowRunGroup>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("workflow_run_groups_pkey");

            entity.ToTable("workflow_run_groups");

            entity.HasIndex(e => new { e.UserId, e.WorkflowId, e.CreatedAt }, "idx_workflow_run_groups_owner_workflow").IsDescending(false, false, true);

            entity.HasIndex(e => new { e.UserId, e.IdempotencyKey }, "workflow_run_groups_user_id_idempotency_key_key").IsUnique();

            entity.Property(e => e.Id)
                .ValueGeneratedNever()
                .HasColumnName("id");
            entity.Property(e => e.BatchId).HasColumnName("batch_id");
            entity.Property(e => e.BatchJobId).HasColumnName("batch_job_id");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.CreatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("created_at");
            entity.Property(e => e.DefinitionSnapshot)
                .HasColumnType("jsonb")
                .HasColumnName("definition_snapshot");
            entity.Property(e => e.ErrorMessage)
                .HasMaxLength(1000)
                .HasColumnName("error_message");
            entity.Property(e => e.IdempotencyKey)
                .HasMaxLength(100)
                .HasColumnName("idempotency_key");
            entity.Property(e => e.RequestHash)
                .HasMaxLength(64)
                .HasColumnName("request_hash");
            entity.Property(e => e.Revision)
                .HasDefaultValue(1L)
                .HasColumnName("revision");
            entity.Property(e => e.Status)
                .HasMaxLength(40)
                .HasColumnName("status");
            entity.Property(e => e.TargetOverrides)
                .HasDefaultValueSql("'{}'::jsonb")
                .HasColumnType("jsonb")
                .HasColumnName("target_overrides");
            entity.Property(e => e.UpdatedAt)
                .HasDefaultValueSql("now()")
                .HasColumnName("updated_at");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.WorkflowId).HasColumnName("workflow_id");
            entity.Property(e => e.WorkflowRevision).HasColumnName("workflow_revision");

            entity.HasOne(d => d.User).WithMany(p => p.WorkflowRunGroups)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflow_run_groups_user_id_fkey");

            entity.HasOne(d => d.Workflow).WithMany(p => p.WorkflowRunGroups)
                .HasForeignKey(d => d.WorkflowId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("workflow_run_groups_workflow_id_fkey");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
