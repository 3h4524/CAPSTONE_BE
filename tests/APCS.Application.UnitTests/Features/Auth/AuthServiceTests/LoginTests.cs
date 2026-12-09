using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Authentication.Dtos;
using APCS.Application.Abstractions.Caching;
using APCS.Application.Abstractions.Email;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.Auth.Common;
using APCS.Application.Features.Auth.Dtos.Request;
using APCS.Application.UnitTests.TestSupport;
using APCS.Common.Constants;
using FluentAssertions;
using Moq;
using RefreshTokenEntity = APCS.Domain.Entities.AuthToken;

namespace APCS.Application.UnitTests.Features.Auth.AuthServiceTests;

[TestClass]
public sealed class LoginTests
{
    private const string IpAddress = "203.0.113.10";
    [TestMethod]
    public async Task LoginAsync_WhenUserDoesNotExist_ReturnsInvalidCredentials()
    {
        var account = new Mock<IAccountService>();
        account.Setup(service => service.FindByEmailAsync("seller@example.com", It.IsAny<CancellationToken>()))
            .ReturnsAsync((AccountInfoDto?)null);

        var result = await AuthTestData.CreateService(account).LoginAsync(CreateRequest(), CancellationToken.None);

        result.Error.Code.Should().Be(ErrorCodes.InvalidCredentials);
        account.Verify(service => service.ValidateCredentialsAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task LoginAsync_WhenUserIsInactive_ReturnsInactiveFailureWithoutCheckingPassword()
    {
        var account = CreateAccountWithUser(AuthTestData.ActiveUser with { IsActive = false });

        var result = await AuthTestData.CreateService(account).LoginAsync(CreateRequest(), CancellationToken.None);

        result.Error.Code.Should().Be(ErrorCodes.UserInactive);
        account.Verify(service => service.ValidateCredentialsAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task LoginAsync_WhenEmailIsNotVerified_ReturnsEmailNotVerifiedWithoutCheckingPassword()
    {
        var account = CreateAccountWithUser(AuthTestData.UnverifiedUser);

        var result = await AuthTestData.CreateService(account).LoginAsync(CreateRequest(), CancellationToken.None);

        // An account pending verification is also inactive; the caller needs the answer that
        // tells it a verification link can be resent.
        result.Error.Code.Should().Be(ErrorCodes.EmailNotVerified);
        account.Verify(service => service.ValidateCredentialsAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task LoginAsync_WhenCredentialsAreRejected_DoesNotPersistOrTouchLogin()
    {
        var account = CreateAccountWithUser(AuthTestData.ActiveUser);
        account.Setup(service => service.ValidateCredentialsAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var unitOfWork = new Mock<IUnitOfWork>();
        var repository = new Mock<IAuthTokenRepository>();

        var result = await AuthTestData.CreateService(account, unitOfWork, repository)
            .LoginAsync(CreateRequest(), CancellationToken.None);

        result.Error.Code.Should().Be(ErrorCodes.InvalidCredentials);
        repository.Verify(
            candidate => candidate.AddAsync(
                It.IsAny<RefreshTokenEntity>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
        account.Verify(service => service.TouchLastLoginAsync(
            It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(context => context.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task LoginAsync_OnThirdFailureFromSameIp_RequiresCaptchaForKnownAndUnknownEmails(bool hasAccount)
    {
        var account = new Mock<IAccountService>();
        account.Setup(service => service.FindByEmailAsync("seller@example.com", CancellationToken.None))
            .ReturnsAsync(hasAccount ? AuthTestData.ActiveUser : null);
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.SetupSequence(store => store.RecordFailureAsync("seller@example.com", IpAddress, 3, CancellationToken.None))
            .ReturnsAsync(false)
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        var captcha = new Mock<ILoginCaptchaVerifier>();
        captcha.SetupGet(verifier => verifier.SiteKey).Returns("site-key");
        var service = AuthTestData.CreateService(account, loginAttempts: attempts, captchaVerifier: captcha);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var failure = await service.LoginAsync(CreateRequest());
            failure.Error.Code.Should().Be(ErrorCodes.InvalidCredentials);
        }

        var result = await service.LoginAsync(CreateRequest());

        result.Error.Code.Should().Be(ErrorCodes.LoginCaptchaRequired);
        result.Error.Details!["captchaSiteKey"].Should().Equal("site-key");
        captcha.Verify(verifier => verifier.VerifyAsync(It.IsAny<string>(), CancellationToken.None), Times.Never);
    }

    [TestMethod]
    [DataRow(null, LoginCaptchaResult.Invalid, ErrorCodes.LoginCaptchaRequired)]
    [DataRow("invalid-token", LoginCaptchaResult.Invalid, ErrorCodes.LoginCaptchaInvalid)]
    [DataRow("valid-looking-token", LoginCaptchaResult.Unavailable, ErrorCodes.LoginCaptchaUnavailable)]
    public async Task LoginAsync_WhenCaptchaIsNotVerified_DoesNotCheckPassword(
        string? token, LoginCaptchaResult verification, string expectedCode)
    {
        var account = CreateAccountWithUser(AuthTestData.ActiveUser);
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.Setup(store => store.HasReachedLimitAsync("seller@example.com", IpAddress, 3, CancellationToken.None))
            .ReturnsAsync(true);
        var captcha = new Mock<ILoginCaptchaVerifier>();
        captcha.SetupGet(verifier => verifier.SiteKey).Returns("site-key");
        captcha.Setup(verifier => verifier.VerifyAsync(It.IsAny<string>(), CancellationToken.None))
            .ReturnsAsync(verification);

        var result = await AuthTestData.CreateService(account, loginAttempts: attempts, captchaVerifier: captcha)
            .LoginAsync(CreateRequest() with { CaptchaToken = token });

        result.Error.Code.Should().Be(expectedCode);
        account.VerifyNoOtherCalls();
        attempts.Verify(store => store.RecordFailureAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int>(), CancellationToken.None), Times.Never);
    }

    [TestMethod]
    public async Task LoginAsync_WhenCaptchaPassesButPasswordIsWrong_KeepsCaptchaRequired()
    {
        var account = CreateAccountWithUser(AuthTestData.ActiveUser);
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.Setup(store => store.HasReachedLimitAsync("seller@example.com", IpAddress, 3, CancellationToken.None))
            .ReturnsAsync(true);
        attempts.Setup(store => store.RecordFailureAsync("seller@example.com", IpAddress, 3, CancellationToken.None))
            .ReturnsAsync(true);
        var captcha = new Mock<ILoginCaptchaVerifier>();
        captcha.SetupGet(verifier => verifier.SiteKey).Returns("site-key");
        captcha.Setup(verifier => verifier.VerifyAsync("captcha-token", CancellationToken.None))
            .ReturnsAsync(LoginCaptchaResult.Valid);
        var service = AuthTestData.CreateService(account, loginAttempts: attempts, captchaVerifier: captcha);

        var result = await service.LoginAsync(CreateRequest() with { CaptchaToken = "captcha-token" });
        var withoutCaptcha = await service.LoginAsync(CreateRequest());

        result.Error.Code.Should().Be(ErrorCodes.InvalidCredentials);
        withoutCaptcha.Error.Code.Should().Be(ErrorCodes.LoginCaptchaRequired);
        attempts.Verify(store => store.ClearAsync(It.IsAny<string>(), It.IsAny<string?>(), CancellationToken.None), Times.Never);
    }

    [TestMethod]
    public async Task LoginAsync_WithValidCredentials_PersistsSessionAndTouchesLastLogin()
    {
        var cancellationToken = new CancellationTokenSource().Token;
        var account = CreateAccountWithUser(AuthTestData.ActiveUser, cancellationToken);
        account.Setup(service => service.ValidateCredentialsAsync(
                AuthTestData.ActiveUser.Id,
                "Password1",
                cancellationToken))
            .ReturnsAsync(true);
        account.Setup(service => service.GetRolesAsync(AuthTestData.ActiveUser.Id, cancellationToken))
            .ReturnsAsync(AuthTestData.Roles);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(context => context.SaveChangesAsync(cancellationToken)).ReturnsAsync(1);
        RefreshTokenEntity? savedToken = null;
        var repository = new Mock<IAuthTokenRepository>();
        repository.Setup(candidate => candidate.AddAsync(
                It.IsAny<RefreshTokenEntity>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<RefreshTokenEntity, bool, CancellationToken>((token, _, _) => savedToken = token)
            .Returns(Task.CompletedTask);
        var jwtService = AuthTestData.CreateJwtService();
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.Setup(store => store.HasReachedLimitAsync("seller@example.com", IpAddress, 3, cancellationToken))
            .ReturnsAsync(true);
        var captcha = new Mock<ILoginCaptchaVerifier>();
        captcha.SetupGet(verifier => verifier.SiteKey).Returns("site-key");
        captcha.Setup(verifier => verifier.VerifyAsync("captcha-token", cancellationToken))
            .ReturnsAsync(LoginCaptchaResult.Valid);

        var result = await AuthTestData.CreateService(account, unitOfWork, repository, jwtService,
                loginAttempts: attempts, captchaVerifier: captcha)
            .LoginAsync(new LoginRequestDto(" Seller@Example.com ", "Password1", new RequestContext(IpAddress, null), CaptchaToken: "captcha-token"), cancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.AccessToken.Should().Be("access-token");
        result.Value.RefreshToken.Should().Be("new-raw-refresh-token");
        result.Value.User!.Roles.Should().Equal(AuthTestData.Roles);
        savedToken.Should().NotBeNull();
        savedToken!.TokenHash.Should().Be("new-refresh-token-hash");
        account.Verify(service => service.FindByEmailAsync("seller@example.com", cancellationToken), Times.Once);
        account.Verify(service => service.TouchLastLoginAsync(
            AuthTestData.ActiveUser.Id, AuthTestData.UtcNow, cancellationToken), Times.Once);
        jwtService.Verify(service => service.GenerateAccessToken(
            AuthTestData.ActiveUser.Id,
            AuthTestData.ActiveUser.Email,
            AuthTestData.Roles), Times.Once);
        unitOfWork.Verify(context => context.SaveChangesAsync(cancellationToken), Times.Once);
        attempts.Verify(store => store.ClearAsync("seller@example.com", IpAddress, cancellationToken), Times.Once);
    }

    [TestMethod]
    public async Task LoginAsync_WhenUserIsAdmin_ReturnsChallengeWithoutPersistingSession()
    {
        var cancellationToken = new CancellationTokenSource().Token;
        var account = CreateAccountWithUser(AuthTestData.ActiveUser, cancellationToken);
        account.Setup(service => service.ValidateCredentialsAsync(
                AuthTestData.ActiveUser.Id,
                "Password1",
                cancellationToken))
            .ReturnsAsync(true);
        account.Setup(service => service.GetRolesAsync(AuthTestData.ActiveUser.Id, cancellationToken))
            .ReturnsAsync(new[] { AuthConstants.AdminRole });
        var cacheService = new Mock<ICacheService>();
        var emailService = new Mock<IEmailService>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var repository = new Mock<IAuthTokenRepository>();

        var result = await AuthTestData.CreateService(
            accountService: account,
            unitOfWork: unitOfWork,
            authTokenRepository: repository,
            cacheService: cacheService,
            emailService: emailService)
            .LoginAsync(new LoginRequestDto(" seller@example.com ", "Password1"), cancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.RequiresTwoFactor.Should().BeTrue();
        result.Value.TempToken.Should().NotBeNullOrWhiteSpace();
        result.Value.TwoFactorExpiresAtUtc.Should().NotBeNull();
        result.Value.AccessToken.Should().BeNull();
        result.Value.RefreshToken.Should().BeNull();

        account.Verify(service => service.TouchLastLoginAsync(
            It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        repository.Verify(candidate => candidate.AddAsync(
            It.IsAny<RefreshTokenEntity>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(context => context.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        emailService.Verify(service => service.SendAsync(
            AuthTestData.ActiveUser.Email,
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Once);
        cacheService.Verify(service => service.SetAsync(
            It.IsAny<string>(),
            It.IsAny<object>(),
            It.IsAny<TimeSpan?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    private static LoginRequestDto CreateRequest() => new("seller@example.com", "Password1", new RequestContext(IpAddress, null));

    private static Mock<IAccountService> CreateAccountWithUser(
        AccountInfoDto user,
        CancellationToken cancellationToken = default)
    {
        var account = new Mock<IAccountService>();
        account.Setup(service => service.FindByEmailAsync("seller@example.com", cancellationToken))
            .ReturnsAsync(user);
        return account;
    }
}
