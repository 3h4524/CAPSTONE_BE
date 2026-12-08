using APCS.Application.Abstractions.Authentication;
using APCS.Application.Features.Auth.Common;
using APCS.Application.Features.Auth.Dtos.Request;
using APCS.Application.Features.Auth.Dtos.Response;
using APCS.Common.Models;

namespace APCS.Application.Features.Auth;

/// <summary>
/// Provides the Auth feature's use cases.
/// </summary>
public interface IAuthService
{
    /// <summary>
    /// Logs in with email and password.
    /// </summary>
    Task<Result<LoginResponseDto>> LoginAsync(
        LoginRequestDto request,
        CancellationToken cancellationToken = default);

    Task<Result<LoginCaptchaChallenge>> RefreshLoginCaptchaAsync(
        RefreshLoginCaptchaRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies an administrator's email OTP and issues the authenticated session.
    /// </summary>
    Task<Result<LoginResponseDto>> VerifyAdminTwoFactorAsync(
        AdminVerifyTwoFactorRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces an expired or pending administrator email OTP.
    /// </summary>
    Task<Result<AdminTwoFactorResponseDto>> ResendAdminTwoFactorAsync(
        AdminResendTwoFactorRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Logs in with a verified Google identity, registering a new account on first sign-in or
    /// linking the identity to an existing account with the same email.
    /// </summary>
    Task<Result<LoginResponseDto>> GoogleLoginAsync(
        GoogleLoginRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers a new account and emails its verification link.
    /// </summary>
    Task<Result<RegisterResponseDto>> RegisterAsync(
        RegisterRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Redeems an email verification token and activates the account.
    /// </summary>
    Task<Result> VerifyEmailAsync(
        VerifyEmailRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Issues a fresh verification email for an account that is still pending verification.
    /// </summary>
    Task<Result> ResendVerificationEmailAsync(
        ResendVerificationEmailRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Refreshes an access token using a refresh token and rotates it.
    /// </summary>
    Task<Result<RefreshTokenResponseDto>> RefreshTokenAsync(
        string? refreshToken,
        RequestContext? context,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes the current refresh token session.
    /// </summary>
    Task<Result> LogoutAsync(
        string? refreshToken,
        RequestContext? context,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the current authenticated user.
    /// </summary>
    Task<Result<AuthenticatedUserResponse>> GetCurrentUserAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a password reset email if the address is registered.
    /// Always reports success so the endpoint cannot discover accounts.
    /// </summary>
    Task<Result> ForgotPasswordAsync(
        ForgotPasswordRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Redeems a password reset token and sets a new password.
    /// </summary>
    Task<Result> ResetPasswordAsync(
        ResetPasswordRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the authenticated user's password after verifying the current one.
    /// </summary>
    Task<Result> ChangePasswordAsync(
        ChangePasswordRequestDto request,
        CancellationToken cancellationToken = default);
}
