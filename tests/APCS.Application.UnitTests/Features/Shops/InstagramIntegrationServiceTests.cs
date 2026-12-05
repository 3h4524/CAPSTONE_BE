using System.Linq.Expressions;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Caching;
using APCS.Application.Abstractions.Instagram;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.Shops;
using APCS.Application.Features.Shops.Dtos.Request;
using APCS.Application.Features.Shops.Validators;
using APCS.Application.UnitTests.TestSupport;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace APCS.Application.UnitTests.Features.Shops;

[TestClass]
public sealed class InstagramIntegrationServiceTests
{
    private readonly Guid userId = Guid.NewGuid();
    private readonly Mock<ICurrentUser> current = new();
    private readonly Mock<IInstagramOAuthClient> oauth = new();
    private readonly Mock<IApiKeyCredentials> credentials = new();
    private readonly Mock<IRepository<InstagramIntegration>> integrations = new();
    private readonly List<InstagramIntegration> rows = [];
    private readonly TestMemoryCache cache = new();
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

    private InstagramIntegrationService Create()
    {
        current.SetupGet(item => item.UserId).Returns(userId);
        current.SetupGet(item => item.IsAuthenticated).Returns(true);
        oauth.SetupGet(item => item.IsConfigured).Returns(true);
        oauth.Setup(item => item.BuildAuthorizationUrl(It.IsAny<string>()))
            .Returns((string state) => $"https://facebook.test/oauth?state={state}");
        oauth.Setup(item => item.BuildReturnUrl(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .Returns((string outcome, string? selection, string? detail) =>
                $"http://localhost:3000/api-keys?instagram={outcome}"
                + (selection is null ? string.Empty : $"&selection={selection}")
                + (detail is null ? string.Empty : $"&reason={detail}"));
        credentials.Setup(item => item.Protect(It.IsAny<string>())).Returns((string token) => $"enc:{token}");
        credentials.Setup(item => item.Unprotect(It.IsAny<string>())).Returns((string token) => token[4..]);
        integrations.Setup(item => item.FindAsync(It.IsAny<Expression<Func<InstagramIntegration, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<InstagramIntegration, bool>> predicate, CancellationToken _) => rows.Where(predicate.Compile()).ToArray());
        integrations.Setup(item => item.AddAsync(It.IsAny<InstagramIntegration>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback((InstagramIntegration row, bool _, CancellationToken _) => rows.Add(row));

        return new InstagramIntegrationService(
            current.Object,
            cache,
            integrations.Object,
            Mock.Of<IRepository<InstagramIntegrationUser>>(),
            Mock.Of<IRepository<User>>(),
            Mock.Of<IUnitOfWork>(),
            credentials.Object,
            Mock.Of<IInstagramAccountClient>(),
            oauth.Object,
            new ConnectInstagramRequestValidator(),
            new ShareInstagramIntegrationRequestValidator(),
            Options.Create(new InstagramOAuthSettings()),
            clock,
            NullLogger<InstagramIntegrationService>.Instance);
    }

    [TestMethod]
    public async Task StartOAuth_StoresAHighEntropyStateAndReturnsAuthorizationUrl()
    {
        var service = Create();

        var result = await service.StartOAuthAsync();

        result.IsSuccess.Should().BeTrue();
        var state = result.Value.AuthorizationUrl.Split("state=", StringSplitOptions.None)[1];
        state.Should().MatchRegex("^[0-9a-f]{64}$");
        (await cache.GetAsync<InstagramIntegrationService.PendingInstagramConnection>(InstagramIntegrationService.StateKey(state)))
            .Should().NotBeNull();
    }

    [TestMethod]
    public async Task Callback_WithInvalidOrReusedState_DoesNotExchangeCode()
    {
        var service = Create();
        var state = "a".PadLeft(64, 'a');
        await cache.SetAsync(
            InstagramIntegrationService.StateKey(state),
            new InstagramIntegrationService.PendingInstagramConnection(state, userId, clock.GetUtcNow().UtcDateTime),
            InstagramIntegrationService.OAuthStateLifetime);

        var invalid = await service.CompleteOAuthAsync("code", "b".PadLeft(64, 'b'), null);
        var denied = await service.CompleteOAuthAsync(null, state, "access_denied");
        var reused = await service.CompleteOAuthAsync("code", state, null);

        invalid.Outcome.Should().Be("expired");
        denied.Outcome.Should().Be("denied");
        reused.Outcome.Should().Be("expired");
        oauth.Verify(item => item.ExchangeCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task Callback_WithMissingPermission_DoesNotSaveConnection()
    {
        var service = Create();
        var state = await StorePendingState();
        oauth.Setup(item => item.ExchangeCodeAsync("code", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new InstagramOAuthToken("access-token", clock.GetUtcNow().AddHours(1).UtcDateTime)));
        oauth.Setup(item => item.GetGrantedPermissionsAsync("access-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlySet<string>>(new HashSet<string>(["instagram_basic"], StringComparer.OrdinalIgnoreCase)));

        var result = await service.CompleteOAuthAsync("code", state, null);

        result.Outcome.Should().Be("missing_permissions");
        rows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task Callback_WithNoProfessionalAccount_ReturnsFriendlyOutcome()
    {
        var service = Create();
        var state = await StorePendingState();
        var permissions = new HashSet<string>([
            "instagram_basic", "instagram_content_publish", "pages_show_list", "pages_read_engagement", "business_management"],
            StringComparer.OrdinalIgnoreCase);
        oauth.Setup(item => item.ExchangeCodeAsync("code", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new InstagramOAuthToken("secret-token", clock.GetUtcNow().AddHours(1).UtcDateTime)));
        oauth.Setup(item => item.GetGrantedPermissionsAsync("secret-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlySet<string>>(permissions));
        oauth.Setup(item => item.GetInstagramAccountsAsync("secret-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlyList<InstagramPageAccount>>([]));

        var result = await service.CompleteOAuthAsync("code", state, null);

        result.Outcome.Should().Be("no_instagram_account");
        result.RedirectUrl.Should().NotContain("secret-token");
        rows.Should().BeEmpty();
    }

    [TestMethod]
    public async Task Callback_WithMultipleAccounts_StoresPendingSelectionAndSavesChosenAccountOnce()
    {
        var service = Create();
        var state = await StorePendingState();
        var permissions = new HashSet<string>([
            "instagram_basic", "instagram_content_publish", "pages_show_list", "pages_read_engagement", "business_management"],
            StringComparer.OrdinalIgnoreCase);
        oauth.Setup(item => item.ExchangeCodeAsync("code", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new InstagramOAuthToken("access-token", clock.GetUtcNow().AddHours(1).UtcDateTime)));
        oauth.Setup(item => item.GetGrantedPermissionsAsync("access-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlySet<string>>(permissions));
        oauth.Setup(item => item.GetInstagramAccountsAsync("access-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success<IReadOnlyList<InstagramPageAccount>>([
                new("page-1", "Page One", "ig-1", "one"),
                new("page-2", "Page Two", "ig-2", "two") ]));

        var callback = await service.CompleteOAuthAsync("code", state, null);
        var selectionId = callback.RedirectUrl.Split("selection=", StringSplitOptions.None)[1];
        var pending = await service.GetPendingSelectionAsync(selectionId);
        var selected = await service.SelectPendingAccountAsync(selectionId, new SelectInstagramAccountRequest("ig-2"));
        var reused = await service.SelectPendingAccountAsync(selectionId, new SelectInstagramAccountRequest("ig-1"));

        callback.Outcome.Should().Be("select");
        pending.IsSuccess.Should().BeTrue();
        pending.Value.Accounts.Should().HaveCount(2);
        selected.IsSuccess.Should().BeTrue();
        selected.Value.InstagramAccountId.Should().Be("ig-2");
        rows.Should().ContainSingle().Which.PageId.Should().Be("page-2");
        reused.IsFailure.Should().BeTrue();
    }

    private async Task<string> StorePendingState()
    {
        var state = new string('c', 64);
        await cache.SetAsync(
            InstagramIntegrationService.StateKey(state),
            new InstagramIntegrationService.PendingInstagramConnection(state, userId, clock.GetUtcNow().UtcDateTime),
            InstagramIntegrationService.OAuthStateLifetime);
        return state;
    }
}
