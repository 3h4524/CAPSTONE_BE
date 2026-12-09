using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using APCS.Application.Abstractions.Authentication;
using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class GoogleLoginCaptchaVerifierTests
{
    [TestMethod]
    [DataRow(true, "example.com", "LOGIN", LoginCaptchaResult.Valid)]
    [DataRow(false, "example.com", "LOGIN", LoginCaptchaResult.Invalid)]
    [DataRow(true, "other.example", "LOGIN", LoginCaptchaResult.Invalid)]
    [DataRow(true, "example.com", "CONTACT", LoginCaptchaResult.Invalid)]
    [DataRow(true, "example.com", null, LoginCaptchaResult.Invalid)]
    public async Task VerifyAsync_ChecksTokenValidityHostnameAndAction(
        bool valid, string hostname, string? action, LoginCaptchaResult expected)
    {
        var handler = new StubHandler(async (request, cancellationToken) =>
        {
            request.RequestUri!.AbsoluteUri.Should()
                .Be("https://recaptchaenterprise.googleapis.com/v1/projects/test-project/assessments");
            request.Headers.GetValues("X-Goog-Api-Key").Should().Equal("api-key");
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var captchaEvent = body.GetProperty("event");
            captchaEvent.GetProperty("token").GetString().Should().Be("captcha-token");
            captchaEvent.GetProperty("siteKey").GetString().Should().Be("site-key");
            captchaEvent.GetProperty("expectedAction").GetString().Should().Be("LOGIN");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { tokenProperties = new { valid, hostname, action } })
            };
        });

        using var client = new HttpClient(handler);
        var result = await CreateVerifier(client).VerifyAsync("captcha-token", CancellationToken.None);

        result.Should().Be(expected);
    }

    [TestMethod]
    public async Task VerifyAsync_WhenGoogleIsUnavailable_DoesNotAcceptToken()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));

        var result = await CreateVerifier(client).VerifyAsync("captcha-token", CancellationToken.None);

        result.Should().Be(LoginCaptchaResult.Unavailable);
    }

    private static GoogleLoginCaptchaVerifier CreateVerifier(HttpClient client) => new(
        client,
        Microsoft.Extensions.Options.Options.Create(new LoginCaptchaOptions
        {
            ApiKey = "api-key", ProjectId = "test-project", SiteKey = "site-key"
        }),
        Microsoft.Extensions.Options.Options.Create(new AppOptions { BaseUrl = "https://example.com" }),
        NullLogger<GoogleLoginCaptchaVerifier>.Instance);

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
