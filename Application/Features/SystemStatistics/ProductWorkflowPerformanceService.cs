using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using APCS.Application.Features.Workflows;
using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.SystemStatistics;

public sealed class ProductWorkflowPerformanceService(IRepository<WorkflowRun> runs, IRepository<WorkflowNodeRun> nodes,
    IRepository<WorkflowNodeAttempt> attempts, TimeProvider time)
{
    private static readonly TimeZoneInfo Bangkok = TimeZoneInfo.FindSystemTimeZoneById("Asia/Bangkok");

    public async Task<ProductWorkflowPerformance?> GetAsync(
        string? month, Guid? workflowId, Guid? batchRunId, int page, long? workflowRevision, int? artworkCount, CancellationToken ct,
        string? videoProfile = null, string? status = null)
    {
        var localNow = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Bangkok).DateTime;
        var currentMonth = new DateTime(localNow.Year, localNow.Month, 1);
        var selected = currentMonth;
        if (month is not null &&
            (!DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out selected)
             || selected.Year < 2 || selected > currentMonth))
            return null;

        var previous = selected.AddMonths(-1);
        var currentEnd = selected == currentMonth ? localNow : selected.AddMonths(1);
        var previousEnd = selected == currentMonth && previous + (currentEnd - selected) < selected
            ? previous + (currentEnd - selected)
            : selected;

        var query = runs.Query();
        if (workflowId is { } id)
            query = query.Where(run => run.WorkflowId == id);
        if (workflowRevision is { } revision)
            query = query.Where(run => run.WorkflowRevision == revision);

        // Multiple artwork runs for one product contribute one duration.
        var products = query.GroupBy(run => new { RunId = run.RunGroupId ?? run.Id, run.ProductId, run.RunGroupId, run.WorkflowId, ProductName = run.Product.Name })
            .Select(group => new {
                group.Key.RunId,
                group.Key.ProductId,
                group.Key.ProductName,
                group.Key.WorkflowId,
                WorkflowRevision = group.Max(run => run.WorkflowRevision),
                ArtworkCount = group.Count(),
                HasFailure = group.Any(run => run.Status == "failed"),
                Status = group.Any(run => run.Status == "failed") ? "failed"
                    : group.Any(run => run.Status == "cancelled") ? "cancelled"
                    : group.Count(run => run.Status == "completed") == group.Count() ? "completed" : "running",
                BatchRunId = group.Key.RunGroupId,
                StartedAt = group.Min(run => run.FirstStartedAt),
                // Older successful runs have CompletedAt but predate FirstCompletedAt. Include that legacy
                // timestamp only when the run itself is completed; cancelled runs also set CompletedAt.
                CompletedAt = group.Count(run => run.FirstCompletedAt != null ||
                    (run.Status == "completed" && run.CompletedAt != null)) == group.Count()
                    ? group.Max(run => run.FirstCompletedAt ?? (run.Status == "completed" ? run.CompletedAt : null))
                    : null });

        if (artworkCount is { } count)
            products = products.Where(row => row.ArtworkCount == count);

        var startUtc = Utc(selected);
        var endUtc = Utc(currentEnd);
        var previousStartUtc = Utc(previous);
        var previousEndUtc = Utc(previousEnd);
        var candidates = await products.Where(row => row.StartedAt != null && (
            (row.CompletedAt >= previousStartUtc && row.CompletedAt < endUtc) ||
            (row.StartedAt >= previousStartUtc && row.StartedAt < endUtc)))
            .Select(row => new ProductWorkflowRow(row.RunId, row.ProductId, row.ProductName, row.BatchRunId, row.StartedAt, row.CompletedAt,
                row.HasFailure, row.Status, row.WorkflowId, row.WorkflowRevision, row.ArtworkCount)).ToListAsync(ct);

        if (videoProfile is not null)
        {
            var profiles = await ProfilesAsync(candidates, ct);
            candidates = candidates.Where(row => profiles.TryGetValue((row.RunId, row.ProductId), out var profile)
                && profile == videoProfile).ToList();
        }
        var runIds = candidates.Select(row => row.RunId).Distinct().ToArray();
        List<ReportAttempt> history = runIds.Length == 0
            ? []
            : await attempts.Query().Where(attempt => attempt.RequestedAt < endUtc && runIds.Contains(
                    attempt.WorkflowNodeRun.WorkflowRun.RunGroupId ?? attempt.WorkflowNodeRun.WorkflowRunId))
                .Select(attempt => new ReportAttempt(
                    attempt.WorkflowNodeRun.WorkflowRun.RunGroupId ?? attempt.WorkflowNodeRun.WorkflowRunId,
                    attempt.WorkflowNodeRun.WorkflowRun.ProductId, attempt.WorkflowNodeRun.NodeType,
                    attempt.Trigger, attempt.Status, attempt.ErrorCode, attempt.RequestedAt, attempt.FinishedAt))
                .ToListAsync(ct);
        var historyByProduct = history.ToLookup(attempt => (attempt.RunId, attempt.ProductId));
        var currentPeriod = Summarize(candidates, historyByProduct, startUtc, endUtc);
        var previousPeriod = Summarize(candidates, historyByProduct, previousStartUtc, previousEndUtc);
        var selectedPeriodRows = candidates.Where(row =>
            (row.CompletedAt >= startUtc && row.CompletedAt < endUtc) ||
            (row.StartedAt >= startUtc && row.StartedAt < endUtc)).ToList();
        var rows = batchRunId is { } batch
            ? products.Where(row => row.BatchRunId == batch)
            : products.Where(row =>
                (row.CompletedAt >= startUtc && row.CompletedAt < endUtc) ||
                (row.StartedAt >= startUtc && row.StartedAt < endUtc));
        if (!string.IsNullOrWhiteSpace(status))
        {
            status = status.Trim().ToLowerInvariant();
            rows = rows.Where(row => row.Status == status);
            selectedPeriodRows = selectedPeriodRows.Where(row => row.Status == status).ToList();
        }

        const int pageSize = 5;
        var rowCount = videoProfile is null ? await rows.CountAsync(ct) : selectedPeriodRows.Count;
        var items = videoProfile is not null
            ? selectedPeriodRows.OrderByDescending(row => row.StartedAt)
                .ThenBy(row => row.RunId).ThenBy(row => row.ProductId).Skip((page - 1) * pageSize).Take(pageSize).ToList()
            : await rows.OrderBy(row => row.StartedAt == null).ThenByDescending(row => row.StartedAt).ThenBy(row => row.RunId)
            .ThenBy(row => row.ProductId).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(row => new ProductWorkflowRow(row.RunId, row.ProductId, row.ProductName, row.BatchRunId, row.StartedAt, row.CompletedAt,
                row.HasFailure, row.Status, row.WorkflowId, row.WorkflowRevision, row.ArtworkCount)).ToListAsync(ct);
        var itemProfiles = await ProfilesAsync(items, ct);
        items = items.Select(row => row with { VideoProfile = itemProfiles.GetValueOrDefault((row.RunId, row.ProductId)) }).ToList();
        var improvement = previousPeriod.AverageSeconds is > 0 && currentPeriod.AverageSeconds is { } average
            ? (previousPeriod.AverageSeconds.Value - average) / previousPeriod.AverageSeconds.Value * 100
            : (double?)null;

        return new(selected.ToString("yyyy-MM", CultureInfo.InvariantCulture), currentPeriod, previousPeriod,
            improvement, items, rowCount, pageSize,
            currentPeriod.RecordedFailureRatePercent - previousPeriod.RecordedFailureRatePercent);
    }

    private async Task<Dictionary<(Guid, Guid), string>> ProfilesAsync(List<ProductWorkflowRow> products, CancellationToken ct)
    {
        if (products.Count == 0) return new();
        var ids = products.Select(row => row.RunId).Distinct().ToArray();
        var keys = products.Select(row => (row.RunId, row.ProductId)).ToHashSet();
        var definitions = await runs.Query().Where(run => ids.Contains(run.RunGroupId ?? run.Id))
            .Select(run => new { RunId = run.RunGroupId ?? run.Id, run.ProductId, run.DefinitionSnapshot })
            .ToListAsync(ct);
        return definitions.Where(run => keys.Contains((run.RunId, run.ProductId)))
            .GroupBy(run => (run.RunId, run.ProductId))
            .Select(group => (group.Key, Profiles: group.Select(run => VideoWorkload(run.DefinitionSnapshot, run.ProductId)).ToArray()))
            .Where(group => group.Profiles.All(profile => profile is not null))
            .ToDictionary(group => group.Key, group => Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(string.Join("\n", group.Profiles.Order(StringComparer.Ordinal))))));
    }

    private static string? VideoWorkload(string snapshot, Guid productId)
    {
        try
        {
            var definition = WorkflowJson.Read<WorkflowDefinition>(snapshot);
            var video = definition.Nodes.FirstOrDefault(node => node.Type == "generate-video");
            if (video is null) return "no-video";
            var config = WorkflowJson.Config<GenerateVideoConfig>(video).ForProduct(productId);
            return WorkflowJson.Write(new
            {
                config.Mode, config.DurationSeconds, config.Target, config.Template, config.TemplateVersion,
                config.OutputFormat, config.AiVideoModelKey, config.AiStudioMode,
                AiSceneDurations = config.AiScenes?.Select(scene => scene.DurationSeconds).ToArray(),
                StandardSceneCount = config.StandardScenes?.Count
            });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<ProductWorkflowAttempt>> GetAttemptsAsync(Guid runId, Guid productId, CancellationToken ct)
    {
        var runSnapshots = await runs.Query()
            .Where(run => run.ProductId == productId && (run.RunGroupId ?? run.Id) == runId)
            .Select(run => new { run.Id, run.DefinitionSnapshot })
            .ToListAsync(ct);
        if (runSnapshots.Count == 0) return [];

        var runIds = runSnapshots.Select(run => run.Id).ToArray();
        var nodeRows = await nodes.Query().Where(node => runIds.Contains(node.WorkflowRunId))
            .Select(node => new ProductNodeHistory(node.Id, node.WorkflowRunId, node.NodeId, node.NodeType, node.Attempt,
                node.Status, node.CreatedAt, node.UpdatedAt, node.Stage, node.ErrorMessage))
            .ToListAsync(ct);
        if (nodeRows.Count == 0) return [];

        var nodeIds = nodeRows.Select(node => node.Id).ToArray();
        var storedAttempts = await attempts.Query().Where(attempt => nodeIds.Contains(attempt.WorkflowNodeRunId))
            .Select(attempt => new StoredNodeAttempt(attempt.WorkflowNodeRunId, attempt.AttemptNumber, attempt.Trigger,
                attempt.Status, attempt.RequestedAt, attempt.StartedAt, attempt.FinishedAt, attempt.ErrorCode,
                attempt.FailureStage, attempt.ErrorSummary))
            .ToListAsync(ct);
        var attemptsByNode = storedAttempts.ToLookup(attempt => attempt.WorkflowNodeRunId);
        var definitions = runSnapshots.ToDictionary(run => run.Id, run => NodeOrder(run.DefinitionSnapshot));
        var result = new List<ProductWorkflowAttempt>();

        foreach (var node in nodeRows.OrderBy(node => definitions[node.WorkflowRunId].GetValueOrDefault(node.NodeId, int.MaxValue))
                     .ThenBy(node => node.CreatedAt).ThenBy(node => node.NodeType))
        {
            var nodeAttempts = attemptsByNode[node.Id].OrderBy(attempt => attempt.RequestedAt)
                .ThenBy(attempt => attempt.AttemptNumber).ToArray();
            result.AddRange(nodeAttempts.Select(attempt => new ProductWorkflowAttempt(node.NodeType, attempt.AttemptNumber,
                attempt.Trigger, attempt.Status, attempt.RequestedAt, attempt.StartedAt, attempt.FinishedAt,
                attempt.ErrorCode, attempt.FailureStage, attempt.ErrorSummary, false)));

            // Node snapshots fill gaps in older runs and expose a stop even when no attempt was written for it.
            if (nodeAttempts.Length == 0 || (node.Status == "cancelled" && nodeAttempts[^1].Status != "cancelled"))
                result.Add(new(node.NodeType, node.Attempt, node.Status == "cancelled" ? "stop" : "node_state",
                    node.Status, node.CreatedAt, null, node.Status is "pending" or "running" or "queued" ? null : node.UpdatedAt,
                    null, node.Status == "failed" ? node.Stage : null, node.ErrorMessage, true));
        }

        return result;
    }

    private static Dictionary<string, int> NodeOrder(string snapshot)
    {
        try
        {
            return WorkflowJson.Read<WorkflowDefinition>(snapshot).Nodes
                .Select((node, index) => (node.Id, index)).ToDictionary(item => item.Id, item => item.index);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static DateTime Utc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(local, Bangkok);

    private static ProductWorkflowPeriod Summarize(List<ProductWorkflowRow> rows,
        ILookup<(Guid, Guid), ReportAttempt> history, DateTime from, DateTime to)
    {
        var products = rows.Where(row => row.CompletedAt >= from && row.CompletedAt < to).ToArray();
        var durations = products.Select(row => row.DurationSeconds!.Value).ToArray();
        var recordedAttempts = products.SelectMany(row => history[(row.RunId, row.ProductId)]
            .Where(attempt => attempt.RequestedAt <= row.CompletedAt && attempt.FinishedAt <= row.CompletedAt)).ToArray();
        var retried = recordedAttempts.Where(attempt => attempt.Trigger != "initial")
            .Select(attempt => (attempt.RunId, attempt.ProductId)).Distinct().Count();
        var errors = recordedAttempts.Where(attempt => attempt.Status == "failed")
            .GroupBy(attempt => new { attempt.NodeType, attempt.ErrorCode })
            .Select(group => new ProductWorkflowError(group.Key.NodeType, group.Key.ErrorCode, group.Count(),
                group.Select(attempt => (attempt.RunId, attempt.ProductId)).Distinct().Count()))
            .OrderByDescending(error => error.FailureCount).ThenBy(error => error.NodeType).Take(10).ToArray();
        var started = rows.Where(row => row.StartedAt >= from && row.StartedAt < to).ToArray();
        var observedAttempts = started.SelectMany(row => history[(row.RunId, row.ProductId)]
            .Where(attempt => attempt.RequestedAt >= row.StartedAt && attempt.RequestedAt < to)).ToArray();
        var observed = observedAttempts.Select(attempt => (attempt.RunId, attempt.ProductId)).Distinct().Count();
        var failures = observedAttempts.Where(attempt => attempt.Status == "failed" && attempt.FinishedAt < to).ToArray();
        var failedProducts = failures.Select(attempt => (attempt.RunId, attempt.ProductId)).Distinct().Count();
        var topErrors = failures.GroupBy(attempt => new { attempt.NodeType, attempt.ErrorCode })
            .Select(group => new ProductWorkflowError(group.Key.NodeType, group.Key.ErrorCode, group.Count(),
                group.Select(attempt => (attempt.RunId, attempt.ProductId)).Distinct().Count()))
            .OrderByDescending(error => error.FailureCount).ThenBy(error => error.NodeType).ThenBy(error => error.ErrorCode)
            .Take(10).ToArray();
        return new(from, to, durations.Length, durations.Sum(), durations.Length == 0 ? null : durations.Average(),
            retried, errors, started.Length, observed, failedProducts, observed == 0 ? null : failedProducts * 100d / observed,
            started.Count(row => row.CompletedAt is null || row.CompletedAt >= to), topErrors);
    }

    private sealed record ReportAttempt(Guid RunId, Guid ProductId, string NodeType, string Trigger, string Status,
        string? ErrorCode, DateTime RequestedAt, DateTime? FinishedAt);
}

public sealed record ProductWorkflowRow(Guid RunId, Guid ProductId, string ProductName, Guid? BatchRunId, DateTime? StartedAt,
    DateTime? CompletedAt, bool HasFailure, string Status, Guid WorkflowId, long WorkflowRevision, int ArtworkCount)
{
    public string? VideoProfile { get; init; }
    public double? DurationSeconds => (CompletedAt - StartedAt)?.TotalSeconds;
}

public sealed record ProductWorkflowPeriod(DateTime FromUtc, DateTime ToUtc, int Count, double TotalSeconds, double? AverageSeconds,
    int RecordedRetriedCount, IReadOnlyList<ProductWorkflowError> Errors,
    int StartedCount, int ObservedCount, int FailedProductCount, double? RecordedFailureRatePercent,
    int UnfinishedCount, IReadOnlyList<ProductWorkflowError> TopErrors);

public sealed record ProductWorkflowPerformance(string Month, ProductWorkflowPeriod Current, ProductWorkflowPeriod Previous,
    double? ImprovementPercent, IReadOnlyList<ProductWorkflowRow> Products, int RowCount, int PageSize, double? FailureRateChangePoints);

public sealed record ProductWorkflowAttempt(string NodeType, int AttemptNumber, string Trigger, string Status,
    DateTime RequestedAt, DateTime? StartedAt, DateTime? FinishedAt, string? ErrorCode, string? FailureStage,
    string? ErrorSummary, bool IsNodeSnapshot);

internal sealed record ProductNodeHistory(Guid Id, Guid WorkflowRunId, string NodeId, string NodeType, int Attempt,
    string Status, DateTime CreatedAt, DateTime UpdatedAt, string? Stage, string? ErrorMessage);

internal sealed record StoredNodeAttempt(Guid WorkflowNodeRunId, int AttemptNumber, string Trigger, string Status,
    DateTime RequestedAt, DateTime? StartedAt, DateTime? FinishedAt, string? ErrorCode, string? FailureStage,
    string? ErrorSummary);

public sealed record ProductWorkflowError(string NodeType, string? ErrorCode, int FailureCount, int ProductCount);
