using APCS.Api.Extensions;
using APCS.Application.Features.WorkflowProducts;
using APCS.Application.Features.WorkflowProducts.Dtos.Request;
using APCS.Common.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace APCS.Api.Controllers;

/// <summary>The products the seller's workflows made, by the run that made each of them.</summary>
[ApiController]
[Authorize(Roles = AuthConstants.UserRole)]
[Route("api/workflow-products")]
public sealed class WorkflowProductsController(IWorkflowProductService service) : ControllerBase
{
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> List([FromQuery] ListWorkflowProductsRequestDto request, CancellationToken cancellationToken) =>
        (await service.ListAsync(request, cancellationToken)).ToActionResult(this);

    [HttpGet("filters")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Filters(CancellationToken cancellationToken) =>
        (await service.GetFiltersAsync(cancellationToken)).ToActionResult(this);

    [HttpGet("{runId:guid}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Get(Guid runId, CancellationToken cancellationToken) =>
        (await service.GetAsync(runId, cancellationToken)).ToActionResult(this);

    /// <summary>A design a workflow's design job made and approved that was never run.</summary>
    [HttpGet("designs/{designId:guid}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetNotStarted(Guid designId, CancellationToken cancellationToken) =>
        (await service.GetNotStartedAsync(designId, cancellationToken)).ToActionResult(this);

    /// <summary>Sends the saved listing to the Printify product the run made, and on to its Etsy listing.</summary>
    [HttpPost("{runId:guid}/push-listing")]
    public async Task<IActionResult> PushListing(Guid runId, CancellationToken cancellationToken) =>
        (await service.PushListingAsync(runId, cancellationToken)).ToActionResult(this);
}
