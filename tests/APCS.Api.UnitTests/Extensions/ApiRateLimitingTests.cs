using System.Reflection;
using APCS.Api.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.RateLimiting;

namespace APCS.Api.UnitTests.Extensions;

[TestClass]
public sealed class ApiRateLimitingTests
{
    [TestMethod]
    [DataRow(typeof(InternalMediaJobsController))]
    [DataRow(typeof(InternalAiShotController))]
    [DataRow(typeof(PayOsWebhookController))]
    public void Controller_CalledByAMachine_OptsOutOfRateLimiting(Type controller)
    {
        controller.GetCustomAttribute<DisableRateLimitingAttribute>().Should().NotBeNull();
    }

}
