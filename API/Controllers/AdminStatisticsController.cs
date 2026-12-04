using System;
using System.Threading;
using System.Threading.Tasks;
using APCS.Application.Features.SystemStatistics;
using APCS.Application.Features.SystemStatistics.Dtos;
using APCS.Common.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace APCS.Api.Controllers;

[Route("api/admin/statistics")]
[ApiController]
[Authorize(Roles = AuthConstants.AdminRole)]
public class AdminStatisticsController(ISystemStatisticsService statisticsService) : ControllerBase
{
    [HttpGet("overview")]
    [ProducesResponseType(typeof(SystemStatisticsOverviewDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOverview([FromQuery] StatisticsFilterDto filter, CancellationToken cancellationToken)
    {
        var result = await statisticsService.GetOverviewAsync(filter, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : BadRequest(result.Error);
    }

    [HttpGet("product-workflow-performance")]
    public async Task<IActionResult> GetProductWorkflowPerformance(
        [FromServices] ProductWorkflowPerformanceService service, CancellationToken cancellationToken,
        [FromQuery] string? month = null, [FromQuery] Guid? workflowId = null,
        [FromQuery] Guid? batchRunId = null, [FromQuery] int page = 1, [FromQuery] long? workflowRevision = null, [FromQuery] int? artworkCount = null,
        [FromQuery] string? videoProfile = null, [FromQuery] string? status = null)
    {
        if (page is < 1 or > 100000) return BadRequest("Invalid page.");
        if (artworkCount is < 1) return BadRequest("Invalid artwork count.");
        var normalizedStatus = status?.Trim().ToLowerInvariant();
        if (normalizedStatus is not null && normalizedStatus is not ("running" or "completed" or "failed" or "cancelled"))
            return BadRequest("Invalid product workflow status.");
        if (videoProfile is not null && (batchRunId.HasValue || videoProfile.Length != 64 || !System.Linq.Enumerable.All(videoProfile, Uri.IsHexDigit)))
            return BadRequest("Invalid video profile.");
        var result = await service.GetAsync(month, workflowId, batchRunId, page, workflowRevision, artworkCount, cancellationToken,
            videoProfile?.ToUpperInvariant(), normalizedStatus);
        return result is null ? BadRequest("Invalid reporting month.") : Ok(result);
    }

    [HttpGet("product-workflow-performance/{runId:guid}/{productId:guid}/attempts")]
    public async Task<IActionResult> GetProductWorkflowAttempts(Guid runId, Guid productId,
        [FromServices] ProductWorkflowPerformanceService service, CancellationToken cancellationToken) =>
        Ok(await service.GetAttemptsAsync(runId, productId, cancellationToken));

    [HttpGet("export")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Export([FromQuery] StatisticsFilterDto filter, CancellationToken cancellationToken)
    {
        var result = await statisticsService.ExportCsvAsync(filter, cancellationToken);
        if (result.IsFailure)
        {
            return BadRequest(result.Error);
        }

        string fileName = $"system_statistics_{filter.TimeRange ?? "30d"}_{DateTime.UtcNow:yyyyMMddHHmmss}.csv";
        return File(result.Value, "text/csv; charset=utf-8", fileName);
    }
}
