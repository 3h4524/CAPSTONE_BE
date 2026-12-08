using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Authentication.Dtos;
using APCS.Application.Abstractions.Caching;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Abstractions.Email;
using APCS.Application.Features.Auth;
using APCS.Application.Features.Auth.Dtos.Request;
using APCS.Common.Constants;
using APCS.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace APCS.Application.UnitTests.TestSupport;

internal static class AuthTestData
{
    public const string RawVerificationToken = "raw-verification-token";
    public const string VerificationTokenHash = "verification-token-hash";
    public const string RawResetToken = "raw-reset-token";
    public const string ResetTokenHash = "reset-token-hash";

    public static readonly DateTimeOffset UtcNow = new(2026, 8, 31, 8, 0, 0, TimeSpan.Zero);

    public static readonly AccountInfoDto ActiveUser = new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        "user@example.com",
        "User Name",
        true,
        true,
        "active",
        null);

    /// <summary>
    /// An account whose email is not verified yet, so it cannot authenticate.
    /// </summary>
    public static readonly AccountInfoDto UnverifiedUser = ActiveUser with
    {
        IsActive = false,
        IsEmailVerified = false
    };

    public static readonly IReadOnlyCollection<string> Roles = new[] { "user" };

    public static FakeTimeProvider CreateTimeProvider() => new(UtcNow);

    public static AuthToken CreateRefreshToken(
        DateTimeOffset? expiresAtUtc = null,
        string tokenHash = "presented-token-hash") => AuthToken.CreateRefreshToken(
        ActiveUser.Id,
        tokenHash,
        expiresAtUtc ?? UtcNow.AddDays(7),
        UtcNow.AddDays(-1));

    public static AuthToken CreateEmailVerificationToken(
        DateTimeOffset? expiresAtUtc = null,
        string tokenHash = VerificationTokenHash) => AuthToken.CreateSingleUseToken(
        ActiveUser.Id,
        AuthTokenTypes.EmailVerification,
        tokenHash,
        expiresAtUtc ?? UtcNow.AddHours(24),
        UtcNow);

    public static AuthToken CreatePasswordResetToken(
        DateTimeOffset? expiresAtUtc = null,
        string tokenHash = ResetTokenHash) => AuthToken.CreateSingleUseToken(
        ActiveUser.Id,
        AuthTokenTypes.PasswordReset,
        tokenHash,
        expiresAtUtc ?? UtcNow.AddMinutes(10),
        UtcNow);

    public static Mock<IJwtService> CreateJwtService()
    {
        var service = new Mock<IJwtService>();
        service.Setup(candidate => candidate.GenerateEmailVerificationToken()).Returns(RawVerificationToken);
        service.Setup(candidate => candidate.HashEmailVerificationToken(RawVerificationToken))
            .Returns(VerificationTokenHash);
        service.Setup(candidate => candidate.GetEmailVerificationExpiresAt(UtcNow))
            .Returns(UtcNow.AddHours(24));
        service.Setup(candidate => candidate.GeneratePasswordResetToken()).Returns(RawResetToken);
        service.Setup(candidate => candidate.HashPasswordResetToken(RawResetToken))
            .Returns(ResetTokenHash);
        service.Setup(candidate => candidate.GetPasswordResetExpiresAt(UtcNow))
            .Returns(UtcNow.AddMinutes(10));
        service.Setup(candidate => candidate.GenerateAccessToken(
                ActiveUser.Id,
                ActiveUser.Email,
                It.IsAny<IReadOnlyCollection<string>>()))
            .Returns(new JwtTokenResultDto("access-token", "new-jwt-id", UtcNow.AddMinutes(15)));
        service.Setup(candidate => candidate.GenerateRefreshToken()).Returns("new-raw-refresh-token");
        service.Setup(candidate => candidate.HashRefreshToken("new-raw-refresh-token"))
            .Returns("new-refresh-token-hash");
        service.Setup(candidate => candidate.GetRefreshTokenExpiresAt(UtcNow))
            .Returns(UtcNow.AddDays(7));
        return service;
    }

    public static Mock<IUnitOfWorkTransaction> CreateTransaction()
    {
        var transaction = new Mock<IUnitOfWorkTransaction>();
        transaction.Setup(candidate => candidate.DisposeAsync()).Returns(ValueTask.CompletedTask);
        return transaction;
    }

    /// <summary>
    /// Creates a validator mock that reports every request as valid, so tests that exercise
    /// <see cref="AuthService"/> business logic are not also exercising FluentValidation rules
    /// covered separately by the feature's validator tests.
    /// </summary>
    public static Mock<IValidator<T>> CreatePassingValidator<T>()
    {
        var validator = new Mock<IValidator<T>>();
        validator.Setup(candidate => candidate.ValidateAsync(It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationResult());
        return validator;
    }


    /// <summary>
    /// Builds an <see cref="AuthService"/> with loose mocks for every dependency a test does not
    /// override, including validators that always pass.
    /// </summary>
    public static AuthService CreateService(
        Mock<IAccountService>? accountService = null,
        Mock<IUnitOfWork>? unitOfWork = null,
        Mock<IAuthTokenRepository>? authTokenRepository = null,
        Mock<IJwtService>? jwtService = null,
        Mock<IGoogleAuthService>? googleAuthService = null,
        Mock<IEmailService>? emailService = null,
        Mock<ICacheService>? cacheService = null,
        Mock<ICurrentUser>? currentUser = null,
        TimeProvider? timeProvider = null,
        IValidator<LoginRequestDto>? loginValidator = null,
        IValidator<GoogleLoginRequestDto>? googleLoginValidator = null,
        IValidator<RegisterRequestDto>? registerValidator = null,
        IValidator<VerifyEmailRequestDto>? verifyEmailValidator = null,
        IValidator<ResendVerificationEmailRequestDto>? resendVerificationEmailValidator = null,
        IValidator<ForgotPasswordRequestDto>? forgotPasswordValidator = null,
        IValidator<ResetPasswordRequestDto>? resetPasswordValidator = null,
        IValidator<ChangePasswordRequestDto>? changePasswordValidator = null,
        IValidator<AdminVerifyTwoFactorRequestDto>? adminVerifyTwoFactorValidator = null,
        IValidator<AdminResendTwoFactorRequestDto>? adminResendTwoFactorValidator = null,
        Mock<ILoginAttemptStore>? loginAttempts = null,
        Mock<ILoginCaptchaService>? loginCaptcha = null) =>
        new(
            (accountService ?? new Mock<IAccountService>()).Object,
            (unitOfWork ?? new Mock<IUnitOfWork>()).Object,
            (authTokenRepository ?? new Mock<IAuthTokenRepository>()).Object,
            (jwtService ?? CreateJwtService()).Object,
            (googleAuthService ?? new Mock<IGoogleAuthService>()).Object,
            (emailService ?? new Mock<IEmailService>()).Object,
            (cacheService ?? new Mock<ICacheService>()).Object,
            (currentUser ?? new Mock<ICurrentUser>()).Object,
            timeProvider ?? CreateTimeProvider(),

            loginValidator ?? CreatePassingValidator<LoginRequestDto>().Object,
            googleLoginValidator ?? CreatePassingValidator<GoogleLoginRequestDto>().Object,
            NullLogger<AuthService>.Instance,
            registerValidator ?? CreatePassingValidator<RegisterRequestDto>().Object,
            verifyEmailValidator ?? CreatePassingValidator<VerifyEmailRequestDto>().Object,
            resendVerificationEmailValidator ?? CreatePassingValidator<ResendVerificationEmailRequestDto>().Object,
            forgotPasswordValidator ?? CreatePassingValidator<ForgotPasswordRequestDto>().Object,
            resetPasswordValidator ?? CreatePassingValidator<ResetPasswordRequestDto>().Object,
            changePasswordValidator ?? CreatePassingValidator<ChangePasswordRequestDto>().Object,
            adminVerifyTwoFactorValidator ?? CreatePassingValidator<AdminVerifyTwoFactorRequestDto>().Object,
            adminResendTwoFactorValidator ?? CreatePassingValidator<AdminResendTwoFactorRequestDto>().Object,
            (loginAttempts ?? new Mock<ILoginAttemptStore>()).Object,
            (loginCaptcha ?? new Mock<ILoginCaptchaService>()).Object,
            CreatePassingValidator<RefreshLoginCaptchaRequestDto>().Object);
}
