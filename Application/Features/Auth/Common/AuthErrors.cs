using APCS.Common.Constants;
using APCS.Common.Models;

namespace APCS.Application.Features.Auth.Common;

/// <summary>
/// Builds every error the Auth feature can return, so wording and codes stay in one place.
/// </summary>
internal static class AuthErrors
{
    public static Error InvalidCredentials() =>
        Error.Unauthorized(ErrorCodes.InvalidCredentials, "Email or password is incorrect.");

    public static Error CaptchaRequired(string siteKey) =>
        CaptchaChallenge(ErrorCodes.LoginCaptchaRequired, "Complete the CAPTCHA to continue signing in.", siteKey);

    public static Error CaptchaInvalid(string siteKey) =>
        CaptchaChallenge(ErrorCodes.LoginCaptchaInvalid, "The CAPTCHA is invalid or expired. Please try again.", siteKey);

    public static Error CaptchaUnavailable() =>
        Error.Failure(ErrorCodes.LoginCaptchaUnavailable, "The CAPTCHA could not be verified right now. Try again later.");

    private static Error CaptchaChallenge(string code, string message, string siteKey) =>
        new(code, message, ErrorType.Forbidden, new Dictionary<string, string[]> { ["captchaSiteKey"] = [siteKey] });

    public static Error EmailNotVerified() =>
        Error.Forbidden(
            ErrorCodes.EmailNotVerified,
            "The account email has not been verified. Check your inbox or request a new verification link.");

    public static Error Inactive() =>
        Error.Forbidden(ErrorCodes.UserInactive, "The account is inactive.");

    public static Error RefreshTokenMissing() =>
        Error.Unauthorized(ErrorCodes.RefreshTokenMissing, "Refresh token is missing.");

    public static Error RefreshTokenInvalid() =>
        Error.Unauthorized(ErrorCodes.RefreshTokenInvalid, "Refresh token is invalid.");

    public static Error RefreshTokenExpired() =>
        Error.Unauthorized(ErrorCodes.RefreshTokenExpired, "Refresh token has expired.");

    public static Error RefreshTokenReused() =>
        Error.Unauthorized(ErrorCodes.RefreshTokenReused, "Refresh token has already been revoked.");

    public static Error EmailAlreadyExists() =>
        Error.Conflict(ErrorCodes.EmailAlreadyExists, "Email is already registered.");

    public static Error RegistrationFailed(IReadOnlyCollection<string> reasons) =>
        Error.Validation(
            "Could not create the account.",
            new Dictionary<string, string[]> { ["identity"] = reasons.ToArray() });

    public static Error VerificationTokenInvalid() =>
        Error.Unauthorized(ErrorCodes.VerificationTokenInvalid, "The verification link is invalid.");

    public static Error VerificationTokenExpired() =>
        Error.Unauthorized(
            ErrorCodes.VerificationTokenExpired,
            "The verification link has expired. Request a new verification email.");

    public static Error PasswordResetTokenInvalid() =>
        Error.Unauthorized(ErrorCodes.PasswordResetTokenInvalid, "The password reset link is invalid.");

    public static Error PasswordResetTokenExpired() =>
        Error.Unauthorized(
            ErrorCodes.PasswordResetTokenExpired,
            "The password reset link has expired. Request a new one.");

    public static Error PasswordIncorrect() =>
        // Validation (400), not Unauthorized (401): this is a bad input value, not an
        // authentication failure, so it must not collide with the client's 401-triggered
        // token-refresh retry logic.
        new(
            ErrorCodes.PasswordIncorrect,
            "The current password is incorrect.",
            ErrorType.Validation,
            new Dictionary<string, string[]> { ["currentPassword"] = ["The current password is incorrect."] });

    public static Error Unauthenticated() =>
        Error.Unauthorized(ErrorCodes.Unauthorized, "The request is not authenticated.");

    public static Error UserNotFound() =>
        Error.NotFound(ErrorCodes.UserNotFound, "User was not found.");

    public static Error GoogleTokenInvalid() =>
        Error.Unauthorized(ErrorCodes.GoogleTokenInvalid, "The Google sign-in could not be verified.");

    public static Error GoogleEmailNotVerified() =>
        Error.Forbidden(
            ErrorCodes.GoogleEmailNotVerified,
            "The Google account's email address is not verified.");

    public static Error AdminTwoFactorInvalid() =>
        Error.Unauthorized(ErrorCodes.AdminTwoFactorInvalid, "The administrator verification code is invalid.");

    public static Error AdminTwoFactorExpired() =>
        Error.Unauthorized(ErrorCodes.AdminTwoFactorExpired, "The administrator verification code has expired.");
}
