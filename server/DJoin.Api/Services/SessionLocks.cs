using System.Collections.Concurrent;

namespace DJoin.Api.Services;

/// <summary>Serializuje zmiany w obrębie jednej sesji (głosy, dodawanie, przejście do następnego).</summary>
public sealed class SessionLocks
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    public async Task<IDisposable> AcquireAsync(Guid sessionId, CancellationToken ct = default)
    {
        var sem = _locks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct);
        return new Releaser(sem);
    }

    private sealed class Releaser(SemaphoreSlim sem) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) sem.Release(); }
    }
}

