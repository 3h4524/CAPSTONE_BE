using System.Security.Claims;
using System.Text.Encodings.Web;
using APCS.Common.Helpers;
using APCS.Infrastructure.Options;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace APCS.Api.Auth;

public sealed class TestReportProxyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<TestReportOptions> reportOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(schemeOptions, logger, encoder)
{
    public const string SchemeName = "TestReportProxy";
    public const string AccessPolicy = "TestReportAccess";
    public const string KeyHeader = "X-APCS-E2E-Proxy-Key";
    private const int KeyLength = 64;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(KeyHeader, out var provided))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var expected = reportOptions.Value.ProxyApiKey;
        if (expected.Length != KeyLength
            || provided.Count != 1
            || provided[0] is not { Length: KeyLength } key
            || !HashHelper.FixedTimeEquals(expected, key))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid test report proxy authentication."));
        }

        var identity = new ClaimsIdentity(SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
