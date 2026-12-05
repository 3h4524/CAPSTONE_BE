using System.Security.Claims;
using APCS.Api.Auth;
using APCS.Infrastructure.Options;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace APCS.Api.UnitTests.Auth;

[TestClass]
public sealed class TestReportProxyAuthenticationHandlerTests
{
    private static readonly string ProxyKey = new('a', 64);

    [TestMethod]
    public async Task AuthenticateAsync_ValidProxyKey_GrantsOnlyTheProxyIdentity()
    {
        var result = await AuthenticateAsync(ProxyKey, ProxyKey);

        result.Succeeded.Should().BeTrue();
        var principal = result.Principal.Should().BeOfType<ClaimsPrincipal>().Subject;
        principal.Identity?.AuthenticationType.Should().Be(TestReportProxyAuthenticationHandler.SchemeName);
        principal.Claims.Should().BeEmpty();
    }

    [TestMethod]
    public async Task AuthenticateAsync_MissingProxyKey_ReturnsNoResult()
    {
        var result = await AuthenticateAsync(ProxyKey, StringValues.Empty);

        result.None.Should().BeTrue();
    }

    [TestMethod]
    public async Task AuthenticateAsync_WrongOrRepeatedProxyKey_Fails()
    {
        var wrong = await AuthenticateAsync(ProxyKey, new string('b', 64));
        var repeated = await AuthenticateAsync(ProxyKey, new StringValues([ProxyKey, ProxyKey]));
        var unconfigured = await AuthenticateAsync(string.Empty, ProxyKey);

        wrong.Failure.Should().NotBeNull();
        repeated.Failure.Should().NotBeNull();
        unconfigured.Failure.Should().NotBeNull();
    }

    private static async Task<AuthenticateResult> AuthenticateAsync(string expected, StringValues provided)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<TestReportOptions>(options => options.ProxyApiKey = expected);
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestReportProxyAuthenticationHandler>(
            TestReportProxyAuthenticationHandler.SchemeName, _ => { });

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (provided.Count > 0)
        {
            context.Request.Headers[TestReportProxyAuthenticationHandler.KeyHeader] = provided;
        }

        return await context.AuthenticateAsync(TestReportProxyAuthenticationHandler.SchemeName);
    }
}
