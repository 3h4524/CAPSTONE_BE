using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using APCS.Application.Features.Shops;
using APCS.Common.Models;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Moq;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class InstagramPublishingServiceTests
{
    public TestContext TestContext { get; set; } = null!;

    private const string AccountId = "ig-account-123";
    private const string Token = "seller-instagram-token";
    private const string ImageUrl = "https://cdn.example.test/product.png";
    private static readonly Guid UserId = Guid.NewGuid();

    [TestMethod]
    public async Task PublishImageAsync_WhenMetaAcceptsImage_CreatesContainerThenPublishesWithTokenAndCaption()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        using var handler = new Handler(requests, request => request.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
            ? JsonResponse("{\"id\":\"container-1\"}")
            : JsonResponse("{\"id\":\"media-1\",\"permalink\":\"https://instagram.com/p/media-1\"}"));
        var service = Create(handler);

        var result = await service.PublishImageAsync(UserId, ImageUrl, "A caption #tag", cancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.MediaId.Should().Be("media-1");
        result.Value.Permalink.Should().Be("https://instagram.com/p/media-1");
        requests.Should().HaveCount(2);
        var create = await requests.ElementAt(0).Content!.ReadAsStringAsync(cancellationToken);
        create.Should().Contain("image_url=https%3A%2F%2Fcdn.example.test%2Fproduct.png");
        create.Should().Contain("caption=A+caption+%23tag");
        create.Should().Contain("access_token=seller-instagram-token");
        requests.ElementAt(1).RequestUri!.AbsolutePath.Should().EndWith("/ig-account-123/media_publish");
        (await requests.ElementAt(1).Content!.ReadAsStringAsync(cancellationToken)).Should().Contain("creation_id=container-1");
    }

    [TestMethod]
    public async Task PublishImageAsync_WhenCaptionIsNull_SendsAnEmptyCaption()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        using var handler = new Handler(requests, request => request.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
            ? JsonResponse("{\"id\":\"container-1\"}")
            : JsonResponse("{\"id\":\"media-1\"}"));
        var service = Create(handler);

        var result = await service.PublishImageAsync(UserId, ImageUrl, null, cancellationToken);

        result.IsSuccess.Should().BeTrue();
        var body = await requests.ElementAt(0).Content!.ReadAsStringAsync(cancellationToken);
        body.Should().Contain("caption=");
    }

    [TestMethod]
    public async Task PublishImageAsync_WhenContainerCreationFails_DoesNotPublish()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        using var handler = new Handler(requests, _ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = JsonContent.Create(new { error = new { message = "invalid image" } })
        });
        var service = Create(handler);

        var result = await service.PublishImageAsync(UserId, ImageUrl, "caption", cancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("instagram.container_failed");
        requests.Should().HaveCount(1);
    }

    [TestMethod]
    public async Task PublishImageAsync_WhenMetaReturnsCode190_MarksConnectionAndRequiresReconnect()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        using var handler = new Handler(requests, _ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = JsonContent.Create(new { error = new { message = "OAuth access token has expired", code = 190, error_subcode = 463 } })
        });
        var integrations = new Mock<IInstagramIntegrationService>();
        integrations.Setup(x => x.GetPublishingCredentialsAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success(new InstagramPublishingCredentials(AccountId, Token)));
        integrations.Setup(x => x.MarkNeedsReconnectAsync(UserId, AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        var service = Create(handler, integrations.Object);

        var result = await service.PublishImageAsync(UserId, ImageUrl, "caption", cancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("instagram.needs_reconnect");
        result.Error.Message.Should().NotContain("expired");
        integrations.Verify(x => x.MarkNeedsReconnectAsync(UserId, AccountId, It.IsAny<CancellationToken>()), Times.Once);
        requests.Should().HaveCount(1);
    }

    [TestMethod]
    public async Task PublishImageAsync_WhenNoInstagramConnectionIsAvailable_ReturnsConflictWithoutCallingMeta()
    {
        var cancellationToken = TestContext.CancellationToken;
        var integrations = new Mock<IInstagramIntegrationService>();
        integrations.Setup(x => x.GetPublishingCredentialsAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Failure<InstagramPublishingCredentials>(Error.Conflict("instagram.not_configured", "not connected")));
        using var handler = new Handler([], _ => throw new InvalidOperationException("Meta must not be called"));
        var service = Create(handler, integrations.Object);

        var result = await service.PublishImageAsync(UserId, ImageUrl, "caption", cancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("instagram.not_configured");
    }

    [TestMethod]
    public async Task PublishImageAsync_WhenImageUrlIsNotAbsolute_RejectsBeforeLoadingConnection()
    {
        var cancellationToken = TestContext.CancellationToken;
        var integrations = new Mock<IInstagramIntegrationService>(MockBehavior.Strict);
        using var handler = new Handler([], _ => throw new InvalidOperationException("Meta must not be called"));
        var service = Create(handler, integrations.Object);

        var result = await service.PublishImageAsync(UserId, "not-a-public-url", "caption", cancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("validation.failed");
        integrations.Verify(x => x.GetPublishingCredentialsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestMethod]
    public async Task PublishAsync_SeveralItems_MakesACarouselOfThemInOrder()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        var next = 0;
        using var handler = new Handler(requests, request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
                return path.EndsWith("/media-1", StringComparison.Ordinal)
                    ? JsonResponse("{\"permalink\":\"https://instagram.com/p/media-1\"}")
                    : JsonResponse("{\"status_code\":\"FINISHED\"}");
            if (path.EndsWith("/media_publish", StringComparison.Ordinal)) return JsonResponse("{\"id\":\"media-1\"}");
            return JsonResponse($"{{\"id\":\"container-{Interlocked.Increment(ref next)}\"}}");
        });
        var service = Create(handler);

        var result = await service.PublishAsync(UserId, [
            new("https://cdn.example.test/a.png"), new("https://cdn.example.test/b.png"), new("https://cdn.example.test/v.mp4", IsVideo: true)],
            "caption", cancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Permalink.Should().Be("https://instagram.com/p/media-1");
        var posts = requests.Where(x => x.Method == HttpMethod.Post).ToArray();
        var bodies = new List<string>();
        foreach (var post in posts) bodies.Add(await post.Content!.ReadAsStringAsync(cancellationToken));
        bodies.Should().HaveCount(5);
        bodies[0].Should().Contain("image_url=https%3A%2F%2Fcdn.example.test%2Fa.png").And.Contain("is_carousel_item=true");
        bodies[1].Should().Contain("image_url=https%3A%2F%2Fcdn.example.test%2Fb.png");
        bodies[2].Should().Contain("media_type=VIDEO").And.Contain("video_url=https%3A%2F%2Fcdn.example.test%2Fv.mp4");
        bodies[3].Should().Contain("media_type=CAROUSEL").And.Contain("children=container-1%2Ccontainer-2%2Ccontainer-3").And.Contain("caption=caption");
        bodies[4].Should().Contain("creation_id=container-4");
        // The video and the carousel are each checked before the post is published.
        requests.Count(x => x.Method == HttpMethod.Get && x.RequestUri!.Query.Contains("status_code")).Should().Be(2);
    }

    [TestMethod]
    public async Task PublishAsync_WhenMetaRefusesAnItem_SaysWhichItemAndMetasCodes()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        using var handler = new Handler(requests, request => request.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
            && requests.Count == 2
            ? new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"message":"An unknown error occurred","code":1,"error_subcode":2207001,"error_user_msg":"The video could not be downloaded.","fbtrace_id":"AbC"}}""",
                    System.Text.Encoding.UTF8, "application/json")
            }
            : JsonResponse("{\"id\":\"container-1\"}"));
        var service = Create(handler);

        var result = await service.PublishAsync(UserId, [new("https://cdn.example.test/a.png"), new("https://cdn.example.test/v.mp4", IsVideo: true)],
            "caption", cancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Message.Should().Contain("item 2 of 2 (video)").And.Contain("The video could not be downloaded.")
            .And.Contain("code 1").And.Contain("subcode 2207001").And.Contain("fbtrace AbC");
    }

    [TestMethod]
    public async Task PublishAsync_OneVideo_IsPublishedAsAReel()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        using var handler = new Handler(requests, request => request.Method == HttpMethod.Get
            ? JsonResponse("{\"status_code\":\"FINISHED\",\"permalink\":\"https://instagram.com/reel/media-1\"}")
            : request.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
                ? JsonResponse("{\"id\":\"container-1\"}")
                : JsonResponse("{\"id\":\"media-1\"}"));
        var service = Create(handler);

        var result = await service.PublishAsync(UserId, [new("https://cdn.example.test/v.mp4", IsVideo: true)], "caption", cancellationToken);

        result.IsSuccess.Should().BeTrue();
        var create = await requests.First(x => x.Method == HttpMethod.Post).Content!.ReadAsStringAsync(cancellationToken);
        create.Should().Contain("media_type=REELS").And.Contain("video_url=");
    }

    [TestMethod]
    public async Task PublishAsync_WhenMetaCannotProcessTheVideo_DoesNotPublish()
    {
        var cancellationToken = TestContext.CancellationToken;
        var requests = new ConcurrentQueue<HttpRequestMessage>();
        using var handler = new Handler(requests, request => request.Method == HttpMethod.Get
            ? JsonResponse("{\"status_code\":\"ERROR\",\"status\":\"Error: video too long\"}")
            : JsonResponse("{\"id\":\"container-1\"}"));
        var service = Create(handler);

        var result = await service.PublishAsync(UserId, [new("https://cdn.example.test/a.png"), new("https://cdn.example.test/v.mp4", IsVideo: true)],
            "caption", cancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("instagram.processing_failed");
        requests.Should().NotContain(x => x.RequestUri!.AbsolutePath.EndsWith("/media_publish", StringComparison.Ordinal));
    }

    private static InstagramPublishingService Create(HttpMessageHandler handler, IInstagramIntegrationService? integrations = null)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/v27.0/") };
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(x => x.CreateClient("InstagramGraph")).Returns(client);
        if (integrations is null)
        {
            var defaultIntegrations = new Mock<IInstagramIntegrationService>();
            defaultIntegrations.Setup(x => x.GetPublishingCredentialsAsync(UserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result.Success(new InstagramPublishingCredentials(AccountId, Token)));
            integrations = defaultIntegrations.Object;
        }
        return new InstagramPublishingService(clients.Object, integrations,
            Microsoft.Extensions.Options.Options.Create(new Infrastructure.Options.InstagramOptions { StatusPollSeconds = 0 }));
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
    };

    private sealed class Handler(ConcurrentQueue<HttpRequestMessage> requests, Func<HttpRequestMessage, HttpResponseMessage> response)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Enqueue(request);
            return Task.FromResult(response(request));
        }
    }
}
