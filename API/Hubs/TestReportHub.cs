using APCS.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace APCS.Api.Hubs;

[Authorize(Policy = TestReportProxyAuthenticationHandler.AccessPolicy)]
public sealed class TestReportHub : Hub
{
}
