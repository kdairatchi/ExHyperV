using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ExHyperV.Research;

// A process-local lease keyed by the canonical owned directory. Each waiter
// holds a reference before waiting, so releasing the last lease can safely
// discard the key without orphaning a waiter on another semaphore.
internal sealed class ResearchRunTransaction : IDisposable
{
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly object tableLock = new();
    private static readonly Dictionary<string, Entry> entries = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private sealed class Entry
    {
        internal readonly SemaphoreSlim Semaphore = new(1, 1);
        internal int References;
    }

    private readonly string ownedDirectory;
    private Entry? held;

    private ResearchRunTransaction(string ownedDirectory, Entry entry)
    {
        this.ownedDirectory = ownedDirectory;
        held = entry;
    }

    internal static async Task<ResearchRunTransaction?> AcquireAsync(
        string ownedDirectory, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Entry entry;
        lock (tableLock)
        {
            if (!entries.TryGetValue(ownedDirectory, out entry!))
            {
                entry = new Entry();
                entries.Add(ownedDirectory, entry);
            }
            entry.References++;
        }

        bool acquired = false;
        try
        {
            acquired = await entry.Semaphore.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            return acquired ? new ResearchRunTransaction(ownedDirectory, entry) : null;
        }
        finally
        {
            if (!acquired) ReleaseReference(ownedDirectory, entry);
        }
    }

    public void Dispose()
    {
        Entry? entry = Interlocked.Exchange(ref held, null);
        if (entry is null) return;
        entry.Semaphore.Release();
        ReleaseReference(ownedDirectory, entry);
    }

    private static void ReleaseReference(string ownedDirectory, Entry entry)
    {
        lock (tableLock)
        {
            if (--entry.References != 0) return;
            entries.Remove(ownedDirectory);
            entry.Semaphore.Dispose();
        }
    }
}
