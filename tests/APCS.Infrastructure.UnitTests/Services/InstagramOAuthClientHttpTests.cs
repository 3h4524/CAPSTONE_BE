using System.Net;
using System.Text;
using APCS.Application.Abstractions.Instagram;
using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Moq;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class InstagramOAuthClientHttpTests
{
    private readonly List<HttpRequestMessage> requests = [];
    private readonly Queue<HttpResponseMessage> responses = [];

    private InstagramOAuthClient Create()
    {
        var handler = new Handler(request =>
        {
            requests.Add(request);
            return responses.Dequeue();
        });
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(x => x.CreateClient("InstagramOAuth"))
            .Returns(new HttpClient(handler, disposeHandler: false));
        return new InstagramOAuthClient(
            factory.Object,
            Microsoft.Extensions.Options.Options.Create(new InstagramOptions
            {
                AppId = "app-id",
                AppSecret = "server-secret",
                ConfigId = "config-id",
                RedirectUri = "https://podivo.io.vn/api/integrations/instagram/oauth/callback",
                GraphVersion = "v27.0"
            }),
            Microsoft.Extensions.Options.Options.Create(new AppOptions { BaseUrl = "http://localhost:3000" }));
    }

    [TestMethod]
    public void BuildAuthorizationUrl_UsesConfigIdWithoutScopesOrSecret()
    {
        var url = Create().BuildAuthorizationUrl("state-value");

        url.Should().StartWith("https://www.facebook.com/v27.0/dialog/oauth?")
            .And.Contain("client_id=app-id")
            .And.Contain("config_id=config-id")
            .And.Contain("response_type=code")
            .And.Contain("state=state-value")
            .And.NotContain("scope=")
            .And.NotContain("server-secret");
    }

    [TestMethod]
    public async Task ExchangeAndGraphReads_LongLivedTokenPermissionsAndPageInstagramAccounts()
    {
        responses.Enqueue(Json("{\"access_token\":\"short-token\",\"expires_in\":3600}"));
        responses.Enqueue(Json("{\"access_token\":\"long-token\",\"expires_in\":7200}"));
        responses.Enqueue(Json("{\"data\":[{\"permission\":\"instagram_basic\",\"status\":\"granted\"}]}"));
        responses.Enqueue(Json("{\"data\":[{\"id\":\"page-1\",\"name\":\"PODIVO\",\"instagram_business_account\":{\"id\":\"ig-1\",\"username\":\"podivo\"}}]}"));
        var client = Create();

        var token = await client.ExchangeCodeAsync("authorization-code");
        var permissions = await client.GetGrantedPermissionsAsync(token.Value.AccessToken);
        var accounts = await client.GetInstagramAccountsAsync(token.Value.AccessToken);

        token.Value.AccessToken.Should().Be("long-token");
        token.Value.ExpiresAtUtc.Should().BeCloseTo(DateTime.UtcNow.AddSeconds(7200), TimeSpan.FromSeconds(5));
        permissions.Value.Should().Contain("instagram_basic");
        accounts.Value.Should().ContainSingle().Which.Should().Be(new InstagramPageAccount("page-1", "PODIVO", "ig-1", "podivo"));
        requests[0].RequestUri!.PathAndQuery.Should().Contain("client_id=app-id").And.Contain("code=authorization-code");
        requests[1].RequestUri!.PathAndQuery.Should().Contain("grant_type=fb_exchange_token").And.Contain("fb_exchange_token=short-token");
        requests[2].RequestUri!.PathAndQuery.Should().Contain("me/permissions").And.Contain("access_token=long-token");
        requests[3].RequestUri!.PathAndQuery.Should().Contain("me/accounts").And.Contain("instagram_business_account");
    }

    [TestMethod]
    public async Task GraphCode190_ReturnsNeedsReconnectWithoutEchoingGraphMessage()
    {
        responses.Enqueue(Json("{\"error\":{\"message\":\"OAuth access token has expired\",\"code\":190,\"error_subcode\":463}}", HttpStatusCode.BadRequest));

        var result = await Create().GetGrantedPermissionsAsync("token");

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("instagram.needs_reconnect");
        result.Error.Message.Should().NotContain("expired");
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
