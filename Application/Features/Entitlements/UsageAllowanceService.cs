using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.BatchMockups.Common;
using APCS.Application.Features.Subscriptions;
using APCS.Application.Features.UsageStatistics;
using APCS.Common.Models;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.Entitlements;

/// <summary>
/// Counts what a Seller on Free or the Pro trial has used and refuses what would go past their
/// allowance. Everything is counted from records the features already write, so nothing new is
/// stored: a run with a video, a design generation, design images, mockups, standard videos and
/// listings.
/// </summary>
public interface IUsageAllowanceService
{
    /// <summary>What the Seller has used and may use; no items on a paid plan.</summary>
    Task<UsageAllowanceSummary> GetAsync(Guid userId, PlanEntitlements entitlements, CancellationToken cancellationToken = default);

    /// <summary>Fails when <paramref name="requested"/> more of <paramref name="code"/> would pass the allowance.</summary>
    Task<Result> RequireAsync(
        Guid userId,
        PlanEntitlements entitlements,
        string code,
        int requested = 1,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class UsageAllowanceService(
    IRepository<WorkflowNodeRun> workflowNodes,
    IRepository<BatchJob> batchJobs,
    IRepository<ApiUsageRecord> usageRecords,
    IRepository<MockupImage> mockups,
    IRepository<PromoVideo> videos,
    IRepository<SystemAiClipReservation> aiReservations,
    IRepository<OpportunityAnalysisRun> opportunityRuns,
    IPlanSettings settings,
    TimeProvider timeProvider) : IUsageAllowanceService
{
    private const string DesignGenerationJob = "design_generation";
    private const string VideoNode = "generate-video";
    private const string StandardVideo = "standard";
    private const string FailedRun = "failed";
    private const string StoppedRun = "cancelled";
    private const string FailedVideo = "failed";
    private const string ReadyVideo = "ready";

    /// <inheritdoc />
    public async Task<UsageAllowanceSummary> GetAsync(
        Guid userId,
        PlanEntitlements entitlements,
        CancellationToken cancellationToken = default)
    {
        if (Window(entitlements) is not { } window)
            return new UsageAllowanceSummary(null, null, null, []);

        var items = new List<UsageAllowanceItem>();
        foreach (var (code, limit) in await LimitsAsync(entitlements, cancellationToken))
            items.Add(new UsageAllowanceItem(code, UsageAllowances.Label(code), await CountAsync(userId, code, window, cancellationToken), limit));

        return new UsageAllowanceSummary(
            window.Scope,
            window.ResetsOn,
            entitlements.MaxMockupsPerRun >= 0 ? entitlements.MaxMockupsPerRun : null,
            items);
    }

    /// <inheritdoc />
    public async Task<Result> RequireAsync(
        Guid userId,
        PlanEntitlements entitlements,
        string code,
        int requested = 1,
        CancellationToken cancellationToken = default)
    {
        if (Window(entitlements) is not { } window) return Result.Success();
        if (!(await LimitsAsync(entitlements, cancellationToken)).TryGetValue(code, out var limit)) return Result.Success();

        var used = await CountAsync(userId, code, window, cancellationToken);
        return used + Math.Max(1, requested) <= limit
            ? Result.Success()
            : Result.Failure(PlanErrors.AllowanceReached(UsageAllowances.Label(code), limit, Math.Max(0, limit - used), window.Scope, window.ResetsOn));
    }

    // Free and configured paid allowances count the UTC calendar month; trial counts its own period.
    private AllowanceWindow? Window(PlanEntitlements entitlements)
    {
        if (entitlements.IsFree)
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var from = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var to = from.AddMonths(1);
            return new AllowanceWindow(UsageAllowances.ScopeFree, from, to, DateOnly.FromDateTime(to));
        }

        if (entitlements.IsTrial && entitlements.TrialEndsAt is { } endsAt)
            return new AllowanceWindow(
                UsageAllowances.ScopeTrial,
                entitlements.TrialStartedAt ?? endsAt.AddDays(-PlanSettingKeys.DefaultTrialDays),
                endsAt,
                DateOnly.FromDateTime(endsAt));

        // A paid plan counts only what it caps per month, also from the 1st.
        if (!entitlements.IsTrial && PaidLimits(entitlements).Count > 0)
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var from = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var to = from.AddMonths(1);
            return new AllowanceWindow(UsageAllowances.ScopePlan, from, to, DateOnly.FromDateTime(to));
        }

        return null;
    }

    // A paid plan's monthly limits; a limit with no value has no limit.
    private static Dictionary<string, int> PaidLimits(PlanEntitlements entitlements)
    {
        var limits = new Dictionary<string, int>();
        Add(PlanFeatures.MonthlyListings, UsageAllowances.Listings);
        Add(PlanFeatures.MonthlyDesignImages, UsageAllowances.DesignImages);
        Add(PlanFeatures.MonthlyMockups, UsageAllowances.Mockups);
        Add(PlanFeatures.MonthlyStandardVideos, UsageAllowances.Videos);
        return limits;

        void Add(string feature, string allowance)
        {
            if (entitlements.Limit(feature) is { } limit)
                limits.Add(allowance, limit);
        }
    }

    private async Task<Dictionary<string, int>> LimitsAsync(PlanEntitlements entitlements, CancellationToken cancellationToken)
    {
        if (entitlements.IsFree)
        {
            var free = (await settings.GetAllowancesAsync(cancellationToken)).Free;
            return new()
            {
                [UsageAllowances.FullRuns] = free.FullRuns,
                [UsageAllowances.DesignRuns] = free.DesignRuns,
                [UsageAllowances.DesignImages] = free.DesignImages,
                [UsageAllowances.Mockups] = free.Mockups,
                [UsageAllowances.Videos] = free.Videos,
                [UsageAllowances.Listings] = free.Listings,
            };
        }

        if (!entitlements.IsTrial) return PaidLimits(entitlements);

        var trial = (await settings.GetAllowancesAsync(cancellationToken)).Trial;
        return new()
        {
            [UsageAllowances.Products] = trial.Products,
            [UsageAllowances.DesignImages] = trial.DesignImages,
            [UsageAllowances.Mockups] = trial.Mockups,
            [UsageAllowances.Videos] = trial.Videos,
            [UsageAllowances.Listings] = trial.Listings,
            [UsageAllowances.LifestyleMockups] = trial.LifestyleMockups,
            [UsageAllowances.AiClips] = trial.AiClips,
            [UsageAllowances.StudioKeyframes] = trial.StudioKeyframes,
            [UsageAllowances.SeoEvaluations] = trial.SeoEvaluations,
            [UsageAllowances.OpportunityAnalyses] = trial.OpportunityAnalyses,
        };
    }

    private Task<int> CountAsync(Guid userId, string code, AllowanceWindow window, CancellationToken cancellationToken) => code switch
    {
        // A run counts as a full run when it has a video step. The runs of one batch video run (one per design)
        // are one full run together. A run that failed or was stopped is not counted, so it can be retried or resumed:
        // going on with it counts it again. A follow-up run (only the steps added since, RunGroupFollowUpService)
        // copies its earlier run's video step and makes no video, so it is not counted again.
        UsageAllowances.FullRuns => workflowNodes.Query()
            .Where(node => node.NodeType == VideoNode && node.WorkflowRun.UserId == userId && node.WorkflowRun.ParentRunId == null
                && node.WorkflowRun.Status != FailedRun && node.WorkflowRun.Status != StoppedRun
                && node.WorkflowRun.CreatedAt >= window.From && node.WorkflowRun.CreatedAt < window.To)
            .Select(node => node.WorkflowRun.RunGroupId ?? node.WorkflowRun.Id)
            .Distinct()
            .CountAsync(cancellationToken),
        UsageAllowances.DesignRuns => batchJobs.Query().CountAsync(
            job => job.UserId == userId && job.JobType == DesignGenerationJob
                && job.StartedAt >= window.From && job.StartedAt < window.To,
            cancellationToken),
        // Design images are those made by a design job; AI studio frames are not.
        UsageAllowances.DesignImages => DesignImageRecords(userId, window).CountAsync(cancellationToken),
        UsageAllowances.Products => DesignImageRecords(userId, window)
            .Where(record => record.ProductId != null)
            .Select(record => record.ProductId)
            .Distinct()
            .CountAsync(cancellationToken),
        UsageAllowances.Mockups => mockups.Query().CountAsync(
            mockup => mockup.Product.UserId == userId && mockup.SourceType == MockupSources.Generated
                && mockup.CreatedAt >= window.From && mockup.CreatedAt < window.To,
            cancellationToken),
        // A video that failed (or whose run was stopped before it was made) is not counted, nor is one that is only ready to be shown:
        // it counts once its file is made (or being made) in the background, so previewing and editing cost nothing.
        UsageAllowances.Videos => videos.Query().CountAsync(
            video => video.Product.UserId == userId && video.Mode == StandardVideo && video.Status != FailedVideo && video.Status != ReadyVideo
                && video.CreatedAt >= window.From && video.CreatedAt < window.To,
            cancellationToken),
        UsageAllowances.Listings => usageRecords.Query().CountAsync(
            record => record.UserId == userId && record.Feature == UsageFeatures.Listing
                && record.CreatedAt >= window.From && record.CreatedAt < window.To,
            cancellationToken),
        UsageAllowances.LifestyleMockups => aiReservations.Query().CountAsync(reservation => reservation.UserId == userId
            && reservation.Kind == "lifestyle" && reservation.ReservedAt >= window.From && reservation.ReservedAt < window.To, cancellationToken),
        UsageAllowances.AiClips => aiReservations.Query().CountAsync(reservation => reservation.UserId == userId
            && reservation.Kind == "clip" && reservation.ReservedAt >= window.From && reservation.ReservedAt < window.To, cancellationToken),
        UsageAllowances.StudioKeyframes => aiReservations.Query().CountAsync(reservation => reservation.UserId == userId
            && reservation.Kind == "keyframe" && reservation.ReservedAt >= window.From && reservation.ReservedAt < window.To, cancellationToken),
        UsageAllowances.SeoEvaluations => aiReservations.Query().CountAsync(reservation => reservation.UserId == userId
            && reservation.Kind == "seo" && reservation.ReservedAt >= window.From && reservation.ReservedAt < window.To, cancellationToken),
        UsageAllowances.OpportunityAnalyses => CountOpportunityAnalysesAsync(userId, window, cancellationToken),
        _ => Task.FromResult(0),
    };

    private Task<int> CountOpportunityAnalysesAsync(Guid userId, AllowanceWindow window, CancellationToken cancellationToken)
    {
        // opportunity_analysis_runs.requested_at is timestamp without time zone and stores UTC clock values
        // with DateTimeKind.Unspecified. Keep the UTC clock values from the allowance window, but match that kind.
        var fromUtcUnspecified = DateTime.SpecifyKind(window.From, DateTimeKind.Unspecified);
        var toUtcUnspecified = DateTime.SpecifyKind(window.To, DateTimeKind.Unspecified);
        return opportunityRuns.Query().CountAsync(run => run.SellerOpportunity.UserId == userId
            && run.RequestedAt >= fromUtcUnspecified && run.RequestedAt < toUtcUnspecified && run.Status != FailedRun,
            cancellationToken);
    }

    private IQueryable<ApiUsageRecord> DesignImageRecords(Guid userId, AllowanceWindow window) =>
        usageRecords.Query().Where(record => record.UserId == userId && record.Feature == UsageFeatures.ImageGeneration
            && record.BatchJobId != null && record.CreatedAt >= window.From && record.CreatedAt < window.To);

    private sealed record AllowanceWindow(string Scope, DateTime From, DateTime To, DateOnly ResetsOn);
}
