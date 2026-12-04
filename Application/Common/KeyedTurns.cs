using System.Collections.Concurrent;

namespace APCS.Application.Common;

/// <summary>Lets one caller at a time through for each key, within this process: work that must not overlap for one shop or product.</summary>
public sealed class KeyedTurns
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> turns = new();

    /// <summary>Waits for the key's turn, held until the result is disposed (once).</summary>
    public async Task<IDisposable> TakeAsync(Guid key, CancellationToken cancellationToken)
    {
        var turn = turns.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellationToken);
        return new Turn(turn);
    }

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        public void Dispose() => turn.Release();
    }
}
