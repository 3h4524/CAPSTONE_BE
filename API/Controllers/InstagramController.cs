using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace APCS.Api.Controllers;

/// <summary>Instagram/Meta connection endpoints.</summary>
[ApiController]
[Route("api/integrations/instagram")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InstagramController(ILogger<InstagramController> logger) : ControllerBase
{
    /// <summary>
    /// Receives the browser redirect from Meta after Instagram authorization.
    /// The OAuth state validation, code exchange and token persistence will be handled by the application service.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("oauth/callback")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public IActionResult OAuthCallback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        [FromQuery(Name = "error_reason")] string? errorReason,
        [FromQuery(Name = "error_description")] string? errorDescription)
    {
        if (string.IsNullOrWhiteSpace(state))
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid Instagram OAuth callback",
                Detail = "The callback is missing the OAuth state."
            });

        // Never log the authorization code, state, or token-bearing query values.
        logger.LogInformation(
            "Instagram OAuth callback received. HasCode={HasCode} HasError={HasError} ErrorReason={ErrorReason}",
            !string.IsNullOrWhiteSpace(code),
            !string.IsNullOrWhiteSpace(error),
            errorReason ?? "none");

        if (!string.IsNullOrWhiteSpace(error))
            return BadRequest(new ProblemDetails
            {
                Title = "Instagram authorization was not granted",
                Detail = errorDescription ?? errorReason ?? error
            });

        if (string.IsNullOrWhiteSpace(code))
            return BadRequest(new ProblemDetails
            {
                Title = "Invalid Instagram OAuth callback",
                Detail = "The callback is missing the authorization code."
            });

        return StatusCode(StatusCodes.Status501NotImplemented, new ProblemDetails
        {
            Title = "Instagram OAuth callback is not wired yet",
            Detail = "The callback route is ready; Meta code exchange and token persistence are the next step."
        });
    }
}
