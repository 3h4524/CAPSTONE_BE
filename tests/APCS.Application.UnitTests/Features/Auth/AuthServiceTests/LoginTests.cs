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
    private static readonly Guid CaptchaId = Guid.Parse("68f73fe0-92d3-4ede-b80c-14e0d47b37a9");
    private static readonly LoginCaptchaChallenge NextCaptcha = new(Guid.Parse("9805ec7c-3172-411e-8c87-048e053643e5"), "image-data");

    public TestContext TestContext { get; set; } = null!;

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
        var cancellationToken = TestContext.CancellationToken;
        var account = new Mock<IAccountService>();
        account.Setup(service => service.FindByEmailAsync("seller@example.com", cancellationToken))
            .ReturnsAsync(hasAccount ? AuthTestData.ActiveUser : null);
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.SetupSequence(store => store.RecordFailureAsync("seller@example.com", IpAddress, 3, cancellationToken))
            .ReturnsAsync(false)
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        var captcha = CreateCaptcha();
        var service = AuthTestData.CreateService(account, loginAttempts: attempts, loginCaptcha: captcha);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var failure = await service.LoginAsync(CreateRequest(), cancellationToken);
            failure.Error.Code.Should().Be(ErrorCodes.InvalidCredentials);
        }

        var result = await service.LoginAsync(CreateRequest(), cancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.LoginCaptchaRequired);
        result.Error.Details!["captchaId"].Should().Equal(NextCaptcha.Id.ToString());
        result.Error.Details!["captchaImage"].Should().Equal(NextCaptcha.Image);
        captcha.Verify(service => service.VerifyAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<string>(), cancellationToken), Times.Never);
    }

    [TestMethod]
    [DataRow(null, ErrorCodes.LoginCaptchaRequired)]
    [DataRow("BAD234", ErrorCodes.LoginCaptchaInvalid)]
    public async Task LoginAsync_WhenCaptchaIsNotVerified_DoesNotCheckPassword(
        string? answer, string expectedCode)
    {
        var cancellationToken = TestContext.CancellationToken;
        var account = CreateAccountWithUser(AuthTestData.ActiveUser, cancellationToken);
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.Setup(store => store.HasReachedLimitAsync("seller@example.com", IpAddress, 3, cancellationToken))
            .ReturnsAsync(true);
        var captcha = CreateCaptcha();

        var result = await AuthTestData.CreateService(account, loginAttempts: attempts, loginCaptcha: captcha)
            .LoginAsync(CreateRequest() with { CaptchaId = CaptchaId, CaptchaAnswer = answer }, cancellationToken);

        result.Error.Code.Should().Be(expectedCode);
        result.Error.Details!["captchaId"].Should().Equal(NextCaptcha.Id.ToString());
        account.VerifyNoOtherCalls();
        attempts.Verify(store => store.RecordFailureAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int>(), cancellationToken), Times.Never);
    }

    [TestMethod]
    public async Task LoginAsync_WhenCaptchaPassesButPasswordIsWrong_KeepsCaptchaRequired()
    {
        var cancellationToken = TestContext.CancellationToken;
        var account = CreateAccountWithUser(AuthTestData.ActiveUser, cancellationToken);
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.Setup(store => store.HasReachedLimitAsync("seller@example.com", IpAddress, 3, cancellationToken))
            .ReturnsAsync(true);
        attempts.Setup(store => store.RecordFailureAsync("seller@example.com", IpAddress, 3, cancellationToken))
            .ReturnsAsync(true);
        var captcha = CreateCaptcha();
        captcha.Setup(service => service.VerifyAsync("seller@example.com", CaptchaId, "CAP234", cancellationToken))
            .ReturnsAsync(true);
        var service = AuthTestData.CreateService(account, loginAttempts: attempts, loginCaptcha: captcha);

        var result = await service.LoginAsync(CreateRequest() with { CaptchaId = CaptchaId, CaptchaAnswer = "CAP234" }, cancellationToken);
        var withoutCaptcha = await service.LoginAsync(CreateRequest(), cancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.InvalidCredentials);
        result.Error.Details!["captchaId"].Should().Equal(NextCaptcha.Id.ToString());
        withoutCaptcha.Error.Code.Should().Be(ErrorCodes.LoginCaptchaRequired);
        attempts.Verify(store => store.ClearAsync(It.IsAny<string>(), It.IsAny<string?>(), cancellationToken), Times.Never);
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
        var captcha = CreateCaptcha();
        captcha.Setup(service => service.VerifyAsync("seller@example.com", CaptchaId, "CAP234", cancellationToken))
            .ReturnsAsync(true);

        var result = await AuthTestData.CreateService(account, unitOfWork, repository, jwtService,
                loginAttempts: attempts, loginCaptcha: captcha)
            .LoginAsync(new LoginRequestDto(" Seller@Example.com ", "Password1", new RequestContext(IpAddress, null), CaptchaId: CaptchaId, CaptchaAnswer: "CAP234"), cancellationToken);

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

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RefreshLoginCaptchaAsync_CreatesImageOnlyForChallengedEmail(bool challenged)
    {
        var cancellationToken = TestContext.CancellationToken;
        var attempts = new Mock<ILoginAttemptStore>();
        attempts.Setup(store => store.HasReachedLimitAsync("seller@example.com", IpAddress, 3, cancellationToken))
            .ReturnsAsync(challenged);
        var captcha = CreateCaptcha();
        var service = AuthTestData.CreateService(loginAttempts: attempts, loginCaptcha: captcha);

        var result = await service.RefreshLoginCaptchaAsync(new RefreshLoginCaptchaRequestDto("seller@example.com", new RequestContext(IpAddress, null)), cancellationToken);

        if (challenged)
        {
            result.Value.Should().Be(NextCaptcha);
        }
        else
        {
            result.Error.Code.Should().Be(ErrorCodes.LoginCaptchaNotRequired);
        }

        captcha.Verify(candidate => candidate.CreateAsync("seller@example.com", cancellationToken),
            challenged ? Times.Once() : Times.Never());
    }

    private static Mock<ILoginCaptchaService> CreateCaptcha()
    {
        var captcha = new Mock<ILoginCaptchaService>();
        captcha.Setup(service => service.CreateAsync("seller@example.com", It.IsAny<CancellationToken>()))
            .ReturnsAsync(NextCaptcha);
        return captcha;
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
