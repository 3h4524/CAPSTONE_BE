using APCS.Application.Abstractions.Persistence;
using APCS.Common.Models;
using Microsoft.Extensions.DependencyInjection;

namespace APCS.Application.Features.Entitlements;

public sealed class SystemPlanUsage(IPlanEntitlementService entitlements, IServiceScopeFactory scopes, TimeProvider time, IPlanSettings planSettings)
{
    public async Task<Result<Guid?>> ReserveAsync(
        Guid userId,
        string kind,
        string dailyFeatureCode,
        string monthlyFeatureCode,
        CancellationToken ct,
        int units = 1)
    {
        var plan = await entitlements.GetAsync(userId, ct);
        var isTrial = plan.IsTrial;
        if (!isTrial && !plan.UsesOnlySystemKeys) return Result.Success<Guid?>(null);

        if (isTrial)
        {
            if (plan.TrialStartedAt is not { } trialStartedAt || plan.TrialEndsAt is not { } trialEndsAt)
                return Result.Failure<Guid?>(ConfigurationMissing(kind));

            var trial = (await planSettings.GetAllowancesAsync(ct)).Trial;
            var (trialDaily, trialTotal) = kind switch
            {
                "clip" => (trial.AiClips, trial.AiClips),
                "keyframe" => (trial.StudioKeyframes, trial.StudioKeyframes),
                "lifestyle" => (trial.LifestyleMockups, trial.LifestyleMockups),
                "seo" => (trial.SeoEvaluations, trial.SeoEvaluations),
                _ => (0, 0),
            };
            if (trialTotal <= 0) return Result.Failure<Guid?>(TrialLimitReached(kind, trialDaily, trialTotal));

            var trialReservationId = Guid.NewGuid();
            await using var trialScope = scopes.CreateAsyncScope();
            var trialUnitOfWork = trialScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var trialState = trialScope.ServiceProvider.GetRequiredService<IWorkflowStateRepository>();
            await using var trialTransaction = await trialUnitOfWork.BeginTransactionAsync(ct);
            var trialReserved = await trialState.TryReserveTrialAiAsync(trialReservationId, userId, time.GetUtcNow().UtcDateTime,
                trialStartedAt, trialEndsAt, kind, trialDaily, trialTotal, ct, units);
            if (!trialReserved) return Result.Failure<Guid?>(TrialLimitReached(kind, trialDaily, trialTotal));
            await trialTransaction.CommitAsync(ct);
            return Result.Success<Guid?>(trialReservationId);
        }

        var quota = plan.ConfiguredSystemQuota(dailyFeatureCode, monthlyFeatureCode);
        if (quota is not { } configured)
            return Result.Failure<Guid?>(ConfigurationMissing(kind));

        var (daily, monthly) = configured;

        var reservationId = Guid.NewGuid();
        // A submitted operation owns its quota even when the surrounding workflow later rolls back.
        await using var scope = scopes.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var state = scope.ServiceProvider.GetRequiredService<IWorkflowStateRepository>();
        await using var tx = await unitOfWork.BeginTransactionAsync(ct);
        var reserved = await state.TryReserveSystemAiAsync(reservationId, userId, time.GetUtcNow().UtcDateTime,
            kind, daily, monthly, ct, units);
        if (!reserved) return Result.Failure<Guid?>(LimitReached(kind, daily, monthly));
        await tx.CommitAsync(ct);
        return Result.Success<Guid?>(reservationId);
    }

    public async Task ReleaseAsync(Guid? reservationId, CancellationToken ct = default)
    {
        if (reservationId is not { } id) return;

        await using var scope = scopes.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var state = scope.ServiceProvider.GetRequiredService<IWorkflowStateRepository>();
        await using var tx = await unitOfWork.BeginTransactionAsync(ct);
        await state.ReleaseSystemAiAsync(id, ct);
        await tx.CommitAsync(ct);
    }

    public static Error LimitReached(string kind, int? daily, int? monthly) =>
        Error.Conflict("SystemPlanQuotaReached",
            $"This plan allows {(daily is null ? "unlimited" : daily)} {kind} per UTC day and {(monthly is null ? "unlimited" : monthly)} per UTC month.");

    public static Error TrialLimitReached(string kind, int daily, int total) =>
        Error.Conflict("TrialAllowanceReached",
            $"Your free trial includes {total} {kind} in total and up to {daily} per UTC day.");

    public static Error ConfigurationMissing(string kind) =>
        Error.Failure("SystemPlanQuotaNotConfigured", $"The {kind} allowance is not configured for this plan. Please contact support.");
}
