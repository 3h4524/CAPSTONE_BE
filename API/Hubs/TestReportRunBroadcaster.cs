using System.Threading;
using System.Threading.Tasks;
using APCS.Application.Features.TestReports;
using Microsoft.AspNetCore.SignalR;

namespace APCS.Api.Hubs;

/// <summary>
/// Reports the state of test runs over the SignalR hub the admin pages already listen to.
/// </summary>
public sealed class TestReportRunBroadcaster(
    IHubContext<NotificationHub> notificationHub,
    IHubContext<TestReportHub> testReportHub) : ITestReportRunBroadcaster
{
    public Task PublishRunChangedAsync(string runId, string status, CancellationToken cancellationToken = default) =>
        Task.WhenAll(
            notificationHub.Clients.Group("Admins").SendAsync("TestReportRunChanged", runId, status, cancellationToken),
            testReportHub.Clients.All.SendAsync("TestReportRunChanged", runId, status, cancellationToken));
}
