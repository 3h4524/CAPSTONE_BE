using APCS.Api.Extensions;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Features.Auth;
using APCS.Application.Features.Auth.Common;
using APCS.Application.Features.Auth.Dtos.Request;
using APCS.Application.Features.Auth.Dtos.Response;
using APCS.Common.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace APCS.Api.Controllers;

/// <summary>
/// Provides authentication endpoints.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAuthService authService) : ControllerBase
{
    /// <summary>
    /// Registers a new account and emails its verification link.
    /// </summary>
    /// <remarks>
    /// No session is issued here: the account stays pending verification until the emailed link
    /// is redeemed through <c>verify-email</c>.
    /// </remarks>
    [AllowAnonymous]
    [HttpPost("register")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ProducesResponseType(typeof(RegisterResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterRequestDto request, CancellationToken cancellationToken)
    {
        var result = await authService.RegisterAsync(request with { Context = GetRequestContext() }, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToActionResult(this);
    }

    /// <summary>
    /// Verifies an account email from the token in the verification link.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("verify-email")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequestDto request, CancellationToken cancellationToken)
    {
        var result = await authService.VerifyEmailAsync(request, cancellationToken);

        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>
    /// Sends a replacement verification email.
    /// </summary>
    /// <remarks>
    /// Answers the same way whether or not the address is registered, so it cannot be used to
    /// discover accounts.
    /// </remarks>
    [AllowAnonymous]
    [HttpPost("resend-verification")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResendVerification(
        ResendVerificationEmailRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await authService.ResendVerificationEmailAsync(
            request with { Context = GetRequestContext() },
            cancellationToken);

        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>
    /// Logs in with email and password.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(LoginResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Login(LoginRequestDto request, CancellationToken cancellationToken)
    {
        var result = await authService.LoginAsync(request with { Context = GetRequestContext() }, cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult(this);
        }

        // An administrator login stops here awaiting the OTP, so no token exists yet.
        if (result.Value.AccessToken is not null && result.Value.ExpiresAtUtc is not null)
        {
            SetAccessTokenCookie(result.Value.AccessToken, result.Value.ExpiresAtUtc.Value);
        }

        if (result.Value.RefreshToken is not null && result.Value.RefreshTokenExpiresAtUtc is not null)
        {
            SetRefreshTokenCookie(result.Value.RefreshToken, result.Value.RefreshTokenExpiresAtUtc.Value);
        }

        return Ok(result.Value);
    }

    [AllowAnonymous]
    [HttpPost("login/captcha")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(LoginCaptchaChallenge), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RefreshLoginCaptcha(
        RefreshLoginCaptchaRequestDto request, CancellationToken cancellationToken)
    {
        var result = await authService.RefreshLoginCaptchaAsync(request with { Context = GetRequestContext() }, cancellationToken);
        return result.ToActionResult(this);
    }

    /// <summary>
    /// Verifies the email OTP required for an administrator login.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("admin/verify-2fa")]
    [EnableRateLimiting(ApiRateLimiting.OtpPolicy)]
    [ProducesResponseType(typeof(LoginResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> VerifyAdminTwoFactor(
        AdminVerifyTwoFactorRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await authService.VerifyAdminTwoFactorAsync(
            request with { Context = GetRequestContext() },
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult(this);
        }

        if (result.Value.AccessToken is not null && result.Value.ExpiresAtUtc is not null)
        {
            SetAccessTokenCookie(result.Value.AccessToken, result.Value.ExpiresAtUtc.Value);
        }

        if (result.Value.RefreshToken is not null && result.Value.RefreshTokenExpiresAtUtc is not null)
        {
            SetRefreshTokenCookie(result.Value.RefreshToken, result.Value.RefreshTokenExpiresAtUtc.Value);
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Sends a replacement email OTP for a pending administrator login.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("admin/resend-otp")]
    [EnableRateLimiting(ApiRateLimiting.OtpPolicy)]
    [ProducesResponseType(typeof(AdminTwoFactorResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ResendAdminTwoFactor(
        AdminResendTwoFactorRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await authService.ResendAdminTwoFactorAsync(
            request with { Context = GetRequestContext() },
            cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : result.ToActionResult(this);
    }

    /// <summary>
    /// Logs in (or registers, on first sign-in) using a Google ID token minted by the client.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("google")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ProducesResponseType(typeof(LoginResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Google(GoogleLoginRequestDto request, CancellationToken cancellationToken)
    {
        var result = await authService.GoogleLoginAsync(
            request with { Context = GetRequestContext() },
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult(this);
        }

        // An administrator login stops here awaiting the OTP, so no token exists yet.
        if (result.Value.AccessToken is not null && result.Value.ExpiresAtUtc is not null)
        {
            SetAccessTokenCookie(result.Value.AccessToken, result.Value.ExpiresAtUtc.Value);
        }

        if (result.Value.RefreshToken is not null && result.Value.RefreshTokenExpiresAtUtc is not null)
        {
            SetRefreshTokenCookie(result.Value.RefreshToken, result.Value.RefreshTokenExpiresAtUtc.Value);
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Refreshes the current access token.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(RefreshTokenResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        var refreshToken = Request.Cookies[AuthConstants.RefreshTokenCookieName];
        var result = await authService.RefreshTokenAsync(refreshToken, GetRequestContext(), cancellationToken);

        if (result.IsFailure)
        {
            ClearAccessTokenCookie();
            ClearRefreshTokenCookie();
            return result.ToActionResult(this);
        }

        SetAccessTokenCookie(result.Value.AccessToken, result.Value.ExpiresAtUtc);
        SetRefreshTokenCookie(result.Value.RefreshToken, result.Value.RefreshTokenExpiresAtUtc);

        return Ok(result.Value);
    }

    /// <summary>
    /// Revokes the current refresh token.
    /// </summary>
    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var refreshToken = Request.Cookies[AuthConstants.RefreshTokenCookieName];
        var result = await authService.LogoutAsync(refreshToken, GetRequestContext(), cancellationToken);

        ClearAccessTokenCookie();
        ClearRefreshTokenCookie();

        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>
    /// Gets the current authenticated user.
    /// </summary>
    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var result = await authService.GetCurrentUserAsync(cancellationToken);
        return result.ToActionResult(this);
    }

    /// <summary>
    /// Sends a password reset email.
    /// </summary>
    /// <remarks>
    /// Always responds 204 whether or not the address is registered, so it cannot be used to
    /// discover accounts.
    /// </remarks>
    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ForgotPassword(
        ForgotPasswordRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await authService.ForgotPasswordAsync(
            request with { Context = GetRequestContext() }, cancellationToken);

        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>
    /// Resets the account password using a token from the reset email.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("reset-password")]
    [EnableRateLimiting(ApiRateLimiting.AuthPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ResetPassword(
        ResetPasswordRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await authService.ResetPasswordAsync(request, cancellationToken);

        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>
    /// Changes the authenticated user's password.
    /// </summary>
    [Authorize]
    [HttpPost("change-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword(
        ChangePasswordRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await authService.ChangePasswordAsync(request, cancellationToken);

        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>
    /// Captures the caller's network details for the audit trail on issued tokens.
    /// </summary>
    /// <remarks>
    /// Always taken from the connection, never from the request body, so a caller cannot choose
    /// what gets recorded against its own session.
    /// </remarks>
    private RequestContext GetRequestContext() =>
        new(
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            Request.Headers.UserAgent.ToString() is { Length: > 0 } userAgent ? userAgent : null);

    private void SetAccessTokenCookie(string accessToken, DateTimeOffset expiresAtUtc)
    {
        Response.Cookies.Append(
            AuthConstants.AccessTokenCookieName,
            accessToken,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Expires = expiresAtUtc,
                Path = "/"
            });
    }

    private void ClearAccessTokenCookie()
    {
        Response.Cookies.Delete(AuthConstants.AccessTokenCookieName, new CookieOptions
        {
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        });
    }

    private void SetRefreshTokenCookie(string refreshToken, DateTimeOffset expiresAtUtc)
    {
        Response.Cookies.Append(
            AuthConstants.RefreshTokenCookieName,
            refreshToken,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Expires = expiresAtUtc,
                Path = "/"
            });
    }

    private void ClearRefreshTokenCookie()
    {
        Response.Cookies.Delete(AuthConstants.RefreshTokenCookieName, new CookieOptions
        {
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/"
        });
    }
}
