using System.Linq.Expressions;
using System.Security.Cryptography;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Commerce;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.Workflows;
using APCS.Domain.Entities;
using FluentAssertions;
using Moq;

namespace APCS.Application.UnitTests.Features.Workflows;

[TestClass]
public sealed class SellerSecretsTests
{
    private readonly Guid userId = Guid.NewGuid();
    private readonly Mock<IApiKeyRepository> keys = new();
    private readonly Mock<IApiKeyCredentials> credentials = new();
    private readonly Mock<IRepository<EtsyIntegration>> integrations = new();
    private readonly Mock<IRepository<InstagramIntegration>> instagramIntegrations = new();
    private readonly Mock<IEtsyShopClient> etsy = new();

    private SellerSecrets Create(ApiKey[] saved, EtsyIntegration[]? shops = null)
    {
        keys.Setup(x => x.ListOwnedAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(saved);
        integrations.Setup(x => x.FindAsync(It.IsAny<Expression<Func<EtsyIntegration, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(shops ?? []);
        return new SellerSecrets(keys.Object, credentials.Object, integrations.Object, instagramIntegrations.Object, etsy.Object);
    }

    private ApiKey Key(string provider, string value, int ageDays) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, ServiceProvider = provider, KeyValueEncrypted = value, CreatedAt = DateTime.UtcNow.AddDays(-ageDays),
    };

    [TestMethod]
    public async Task UnreadableAsync_APrintifyKeySavedWithAnotherKeyRing_IsNamed()
    {
        credentials.Setup(x => x.Unprotect("other-ring")).Throws(new CryptographicException("The key was not found in the key ring."));
        var secrets = Create([Key("printify", "other-ring", 1), Key("ideogram", "other-ring", 0)]);

        (await secrets.UnreadableAsync(userId, printifyKey: true, etsyShop: false, CancellationToken.None)).Should().Be("Printify API key");
        // Only the keys the step needs are read.
        (await secrets.UnreadableAsync(userId, printifyKey: false, etsyShop: false, CancellationToken.None)).Should().BeNull();
    }

    [TestMethod]
    public async Task UnreadableAsync_TheNewestPrintifyKeyReadsHere_IsFine()
    {
        credentials.Setup(x => x.Unprotect("other-ring")).Throws(new CryptographicException());
        credentials.Setup(x => x.Unprotect("this-ring")).Returns("token");
        // The key publishing uses is the newest one, as on API Keys.
        var secrets = Create([Key("printify", "other-ring", 5), Key(" Printify ", "this-ring", 1)]);

        (await secrets.UnreadableAsync(userId, printifyKey: true, etsyShop: false, CancellationToken.None)).Should().BeNull();
    }

    [TestMethod]
    public async Task UnreadableAsync_AnEtsyShopWhoseRefreshTokenIsUnreadable_IsNamed()
    {
        etsy.Setup(x => x.Unprotect("other-ring")).Throws(new CryptographicException());
        var shop = new EtsyIntegration { Id = Guid.NewGuid(), UserId = userId, EtsyShopId = "1", ShopName = "Shop", EtsyOauthTokenEncrypted = "access", EtsyRefreshTokenEncrypted = "other-ring" };
        var secrets = Create([], [shop]);

        (await secrets.UnreadableAsync(userId, printifyKey: true, etsyShop: true, CancellationToken.None)).Should().Be("Etsy connection");
    }

    [TestMethod]
    public async Task UnreadableAsync_NothingSaved_IsFine()
    {
        var secrets = Create([]);

        (await secrets.UnreadableAsync(userId, printifyKey: true, etsyShop: true, CancellationToken.None)).Should().BeNull();
    }
}
