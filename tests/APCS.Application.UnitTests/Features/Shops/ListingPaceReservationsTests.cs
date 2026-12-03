using APCS.Application.Features.Shops;
using FluentAssertions;

namespace APCS.Application.UnitTests.Features.Shops;

[TestClass]
public sealed class ListingPaceReservationsTests
{
    private readonly Guid userId = Guid.NewGuid();

    [TestMethod]
    public async Task ReserveAsync_AListingAlreadyOnItsWay_IsCountedForTheNextUntilItsHoldEnds()
    {
        var reservations = new ListingPaceReservations();
        var seen = new List<int>();
        Task<ListingPaceDecision> Check(int going) { seen.Add(going); return Task.FromResult(ListingPaceDecision.Go); }

        var (_, first) = await reservations.ReserveAsync(userId, Check, default);
        var (_, second) = await reservations.ReserveAsync(userId, Check, default);
        first!.Dispose();
        first.Dispose();
        await reservations.ReserveAsync(userId, Check, default);

        seen.Should().Equal(0, 1, 1);
        second!.Dispose();
        reservations.Going(userId).Should().Be(1);
    }

    [TestMethod]
    public async Task ReserveAsync_KeptBackByThePace_HoldsNoPlace()
    {
        var reservations = new ListingPaceReservations();

        var (decision, hold) = await reservations.ReserveAsync(userId,
            _ => Task.FromResult(new ListingPaceDecision(false, DateTime.UtcNow, "pace")), default);

        decision.Allowed.Should().BeFalse();
        hold.Should().BeNull();
        reservations.Going(userId).Should().Be(0);
    }

    [TestMethod]
    public async Task ReserveAsync_TwoStepsOfOneSellerAtOnce_CheckOneAfterTheOther()
    {
        var reservations = new ListingPaceReservations();
        var firstChecking = new TaskCompletionSource();
        var letFirstGo = new TaskCompletionSource();
        var seen = new List<int>();

        var first = reservations.ReserveAsync(userId, async going =>
        {
            firstChecking.SetResult();
            await letFirstGo.Task;
            seen.Add(going);
            return ListingPaceDecision.Go;
        }, default);
        await firstChecking.Task;
        var second = reservations.ReserveAsync(userId, going => { seen.Add(going); return Task.FromResult(ListingPaceDecision.Go); }, default);
        second.IsCompleted.Should().BeFalse("the second waits while the first is checking");
        letFirstGo.SetResult();
        await Task.WhenAll(first, second);

        seen.Should().Equal(0, 1);
    }
}
