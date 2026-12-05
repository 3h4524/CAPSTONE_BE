using APCS.Api.Extensions;
using APCS.Application.Features.Shops;
using APCS.Application.Features.Shops.Dtos.Request;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Common.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace APCS.Api.Controllers;

/// <summary>Seller-owned Instagram connections and publishing access.</summary>
[ApiController]
[Authorize(Roles = AuthConstants.UserRole)]
[Route("api/integrations/instagram")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InstagramController(IInstagramIntegrationService service) : ControllerBase
{
    /// <summary>Redirects the signed-in user to Facebook Login for Business.</summary>
    [HttpGet("connect")]
    public async Task<IActionResult> Connect(CancellationToken cancellationToken)
    {
        var result = await service.GetConnectUrlAsync(cancellationToken);
        return result.IsSuccess ? Redirect(result.Value) : result.ToActionResult(this);
    }

    /// <summary>Completes Instagram Business Login and redirects the browser back to the FE.</summary>
    [AllowAnonymous]
    [HttpGet("oauth/callback")]
    public async Task<IActionResult> OAuthCallback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken cancellationToken)
    {
        var result = await service.CompleteOAuthAsync(code, state, error, cancellationToken);
        return Redirect(result.RedirectUrl);
    }

    /// <summary>Lists accounts waiting for the current user to choose after OAuth.</summary>
    [HttpGet("oauth/pending/{selectionId}")]
    public async Task<IActionResult> PendingSelection(string selectionId, CancellationToken cancellationToken) =>
        (await service.GetPendingSelectionAsync(selectionId, cancellationToken)).ToActionResult(this);

    /// <summary>Consumes a pending OAuth selection and stores the chosen account.</summary>
    [HttpPost("oauth/select/{selectionId}")]
    public async Task<IActionResult> SelectAccount(
        string selectionId,
        SelectInstagramAccountRequest request,
        CancellationToken cancellationToken) =>
        (await service.SelectPendingAccountAsync(selectionId, request, cancellationToken)).ToActionResult(this);

    /// <summary>Lists Instagram connections owned by or shared with the current user.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<InstagramIntegrationResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        (await service.ListAsync(cancellationToken)).ToActionResult(this);

    /// <summary>
    /// Connects an Instagram account. The backend resolves and validates the account ID from the supplied token;
    /// the token is encrypted before it is persisted and is never returned.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(InstagramIntegrationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Connect([FromBody] ConnectInstagramRequest request, CancellationToken cancellationToken) =>
        (await service.ConnectAsync(request, cancellationToken)).ToActionResult(this);

    /// <summary>Shares an owned Instagram connection with another active user.</summary>
    [HttpPost("{id:guid}/users")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Share(Guid id, [FromBody] ShareInstagramIntegrationRequest request, CancellationToken cancellationToken) =>
        (await service.ShareAsync(id, request, cancellationToken)).ToActionResult(this);

    /// <summary>Revokes another user's access to an owned Instagram connection.</summary>
    [HttpDelete("{id:guid}/users/{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Unshare(Guid id, Guid userId, CancellationToken cancellationToken) =>
        (await service.UnshareAsync(id, userId, cancellationToken)).ToActionResult(this);

    /// <summary>Disconnects an owned Instagram account and removes its stored token.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Disconnect(Guid id, CancellationToken cancellationToken) =>
        (await service.DisconnectAsync(id, cancellationToken)).ToActionResult(this);
}
