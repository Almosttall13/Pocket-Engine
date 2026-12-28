using System.Collections.Immutable;

namespace PocketEngine.Client.Core;

/// <summary>Who holds client memory in the <see cref="ResourceLedger"/> (Milestone 4 B5, TD-04).</summary>
public enum ResourceOwner
{
    /// <summary>Decoded card art.</summary>
    Artwork,
    /// <summary>Baked printed cards (Full and board), the full-size drawing while a card is baked, and bakes evicted while still on screen.</summary>
    PrintedBakes,
    /// <summary>Decoded card-part layers, tinted backgrounds and the kept grey texture.</summary>
    CardParts,
    /// <summary>The scene text cache's estimated shaped-run bytes.</summary>
    TextCache,
    /// <summary>The small pictures of the energy effects.</summary>
    Effects,
}

/// <summary>One owner's line of the ledger.</summary>
public sealed record ResourceOwnerUsage(ResourceOwner Owner, long HeldBytes, long PeakBytes, long LimitBytes, int Denials, int Overdrafts, long ReclaimedBytes);

/// <summary>The ledger at one moment: the combined budget, what every owner holds, and the totals.</summary>
public sealed record ResourceLedgerSnapshot(long BudgetBytes, long HeldBytes, long PeakBytes, int Denials, int Overdrafts, int Underflows,
    ImmutableArray<ResourceOwnerUsage> Owners)
{
    public ResourceOwnerUsage this[ResourceOwner owner] => Owners[(int)owner];
}

/// <summary>
/// One account of the memory the client holds, by owner, under one combined budget (Milestone 4 B5). Every owner reserves before it
/// allocates and releases when it lets go, so the ledger's total is everything the client holds.
/// <para>
/// <see cref="TryReserve"/> is for memory an owner can do without (a decode that can show a placeholder and retry, a prebake, a cached
/// text run): it fails when the owner's own limit or the combined budget would be passed, after asking the other owners to give back
/// what they hold idle. <see cref="Charge"/> is for memory the client cannot do without (the parts a card is baked from, a bake a face
/// on screen waits for): it is always counted, asks the others to give back first, and counts an overdraft when the budget is still passed.
/// </para>
/// Thread-safe. The ledger never holds its lock while it calls an owner's reclaimer, so an owner may reserve or release from inside its own
/// lock.
/// </summary>
public sealed class ResourceLedger
{
    private static readonly int OwnerCount = Enum.GetValues<ResourceOwner>().Length;
    private readonly object _gate = new();
    private readonly long[] _held = new long[OwnerCount], _peak = new long[OwnerCount], _limit = new long[OwnerCount], _reclaimed = new long[OwnerCount];
    private readonly int[] _denials = new int[OwnerCount], _overdrafts = new int[OwnerCount];
    private readonly List<(ResourceOwner Owner, Func<long, long> Reclaim)> _reclaimers = [];
    private long _total, _peakTotal;
    private int _underflows;

    /// <param name="budgetBytes">The combined budget, for every owner together.</param>
    /// <param name="limits">An owner's own cap inside the combined budget; an owner not named has none but the budget.</param>
    public ResourceLedger(long budgetBytes, IReadOnlyDictionary<ResourceOwner, long>? limits = null)
    {
        if (budgetBytes <= 0) throw new ArgumentOutOfRangeException(nameof(budgetBytes));
        _budget = budgetBytes;
        for (int i = 0; i < OwnerCount; i++) _limit[i] = long.MaxValue;
        if (limits != null) foreach (var (owner, limit) in limits) SetLimit(owner, limit);
    }

    /// <summary>The combined budget.</summary>
    public long BudgetBytes { get { lock (_gate) return _budget; } }
    private long _budget;

    /// <summary>Changes the combined budget (the owner's setting, and checks). What is held stays; nothing new is reserved past it.</summary>
    public void SetBudget(long budgetBytes)
    {
        if (budgetBytes <= 0) throw new ArgumentOutOfRangeException(nameof(budgetBytes));
        lock (_gate) _budget = budgetBytes;
    }

    /// <summary>Raised after bytes are released (on the releasing thread, outside the ledger's lock), so an owner that was denied can try again.</summary>
    public event Action? Released;

    /// <summary>Sets an owner's own cap (<see cref="long.MaxValue"/> for none).</summary>
    public void SetLimit(ResourceOwner owner, long limitBytes)
    {
        if (limitBytes <= 0) throw new ArgumentOutOfRangeException(nameof(limitBytes));
        lock (_gate) _limit[(int)owner] = limitBytes;
    }

    /// <summary>An owner's own cap, or <see cref="long.MaxValue"/>.</summary>
    public long Limit(ResourceOwner owner) { lock (_gate) return _limit[(int)owner]; }

    /// <summary>What an owner holds now.</summary>
    public long Held(ResourceOwner owner) { lock (_gate) return _held[(int)owner]; }

    /// <summary>What every owner holds now, together.</summary>
    public long HeldBytes { get { lock (_gate) return _total; } }

    /// <summary>
    /// Registers how an owner gives back what it holds idle: called with the bytes wanted, it lets go of what it can (releasing it through the
    /// ledger) and returns the bytes it let go. It may be called on any thread; an owner that can only let go on its own thread returns 0 and
    /// lets go later. Dispose the result to unregister.
    /// </summary>
    public IDisposable RegisterReclaimer(ResourceOwner owner, Func<long, long> reclaim)
    {
        var entry = (owner, reclaim);
        lock (_gate) _reclaimers.Add(entry);
        return new Registration(() => { lock (_gate) _reclaimers.Remove(entry); });
    }

    /// <summary>
    /// Reserves <paramref name="bytes"/> for <paramref name="owner"/> when they fit its limit and the combined budget, asking the other owners
    /// to give back idle memory first when the budget is short. False (and a denial counted) when they do not fit.
    /// </summary>
    public bool TryReserve(ResourceOwner owner, long bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        int o = (int)owner;
        lock (_gate)
        {
            if (_held[o] + bytes > _limit[o]) { _denials[o]++; return false; }
            if (_total + bytes <= _budget) { Add(o, bytes); return true; }
        }
        Reclaim(owner, bytes);
        lock (_gate)
        {
            if (_held[o] + bytes <= _limit[o] && _total + bytes <= _budget) { Add(o, bytes); return true; }
            _denials[o]++; return false;
        }
    }

    /// <summary>True when <paramref name="bytes"/> more fit the owner's limit and the combined budget now, without asking anyone to give back.</summary>
    public bool Fits(ResourceOwner owner, long bytes)
    {
        lock (_gate) return _held[(int)owner] + bytes <= _limit[(int)owner] && _total + bytes <= _budget;
    }

    /// <summary>
    /// Counts <paramref name="bytes"/> the client cannot do without for <paramref name="owner"/>. When they pass the combined budget the other
    /// owners are asked to give back idle memory first; an overdraft is counted when the budget is still passed. Always counted.
    /// </summary>
    public void Charge(ResourceOwner owner, long bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        int o = (int)owner;
        bool fits;
        lock (_gate) fits = _total + bytes <= _budget;
        if (!fits) Reclaim(owner, bytes);
        lock (_gate)
        {
            if (_total + bytes > _budget || _held[o] + bytes > _limit[o]) _overdrafts[o]++;
            Add(o, bytes);
        }
    }

    /// <summary>Releases bytes an owner reserved or was charged. Releasing more than it holds is counted as an underflow and clamped.</summary>
    public void Release(ResourceOwner owner, long bytes)
    {
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
        if (bytes == 0) return;
        int o = (int)owner;
        lock (_gate)
        {
            if (bytes > _held[o]) { _underflows++; bytes = _held[o]; }
            _held[o] -= bytes; _total -= bytes;
        }
        Released?.Invoke();
    }

    /// <summary>Asks the owners to give back what they hold idle, up to <paramref name="bytes"/>; returns the bytes given back.</summary>
    public long ReclaimIdle(long bytes) => Reclaim(null, bytes);

    /// <summary>The ledger now.</summary>
    public ResourceLedgerSnapshot Snapshot()
    {
        lock (_gate)
        {
            var owners = Enumerable.Range(0, OwnerCount).Select(i => new ResourceOwnerUsage((ResourceOwner)i, _held[i], _peak[i], _limit[i], _denials[i],
                _overdrafts[i], _reclaimed[i])).ToImmutableArray();
            return new(_budget, _total, _peakTotal, _denials.Sum(), _overdrafts.Sum(), _underflows, owners);
        }
    }

    /// <summary>Starts every peak again from what is held now (checks and diagnostic runs).</summary>
    public void ResetPeaks()
    {
        lock (_gate) { Array.Copy(_held, _peak, OwnerCount); _peakTotal = _total; }
    }

    private void Add(int owner, long bytes)
    {
        _held[owner] += bytes; _total += bytes;
        _peak[owner] = Math.Max(_peak[owner], _held[owner]); _peakTotal = Math.Max(_peakTotal, _total);
    }

    /// <summary>
    /// The order owners are asked to give back idle memory: the cheapest to make again first (a text run is shaped again in microseconds, the
    /// parts are decoded again for the next bake, art is decoded again off the UI thread, a bake is drawn again on it).
    /// </summary>
    private static readonly ResourceOwner[] ReclaimOrder = [ResourceOwner.TextCache, ResourceOwner.Effects, ResourceOwner.CardParts, ResourceOwner.Artwork, ResourceOwner.PrintedBakes];

    /// <summary>Asks every owner but <paramref name="requester"/>, in <see cref="ReclaimOrder"/>, until the budget has room for <paramref name="bytes"/> more.</summary>
    private long Reclaim(ResourceOwner? requester, long bytes)
    {
        (ResourceOwner Owner, Func<long, long> Reclaim)[] reclaimers;
        lock (_gate) reclaimers = _reclaimers.Where(r => r.Owner != requester).OrderBy(r => Array.IndexOf(ReclaimOrder, r.Owner)).ToArray();
        long freed = 0;
        foreach (var (owner, reclaim) in reclaimers)
        {
            long wanted;
            lock (_gate) wanted = requester == null ? bytes - freed : _total + bytes - _budget;
            if (wanted <= 0) break;
            long given = Math.Max(0, reclaim(wanted));
            freed += given;
            lock (_gate) _reclaimed[(int)owner] += given;
        }
        return freed;
    }

    private sealed class Registration(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
