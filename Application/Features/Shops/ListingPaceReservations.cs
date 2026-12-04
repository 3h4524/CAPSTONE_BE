using APCS.Application.Common;

namespace APCS.Application.Features.Shops;

/// <summary>
/// The listings this process is sending to each seller's Etsy shop right now. Publish steps of one seller run side by
/// side, and a listing only counts toward the shop's pace once it is sent: without this, each step would check the pace
/// before the others had sent theirs, and together they would go past it.
/// </summary>
public sealed class ListingPaceReservations
{
    private readonly Dictionary<Guid, int> going = [];
    private readonly KeyedTurns turns = new();

    /// <summary>
    /// Checks the seller's pace, counting the listings already on their way, and when one more may go, holds its
    /// place until the returned hold is disposed (once the listing is sent, or was not sent after all).
    /// </summary>
    /// <param name="check">Asks the pace, given how many listings of the seller are on their way.</param>
    public async Task<(ListingPaceDecision Decision, IDisposable? Hold)> ReserveAsync(Guid userId,
        Func<int, Task<ListingPaceDecision>> check, CancellationToken cancellationToken)
    {
        // One check at a time per seller, so two steps never both take the last place.
        using var turn = await turns.TakeAsync(userId, cancellationToken);
        var decision = await check(Going(userId));
        if (!decision.Allowed)
            return (decision, null);
        lock (going) going[userId] = going.GetValueOrDefault(userId) + 1;
        return (decision, new Hold(this, userId));
    }

    /// <summary>How many listings of the seller are on their way.</summary>
    public int Going(Guid userId)
    {
        lock (going) return going.GetValueOrDefault(userId);
    }

    private void Release(Guid userId)
    {
        lock (going)
        {
            if (going.GetValueOrDefault(userId) <= 1) going.Remove(userId);
            else going[userId]--;
        }
    }

    private sealed class Hold(ListingPaceReservations owner, Guid userId) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) owner.Release(userId);
        }
    }
}
