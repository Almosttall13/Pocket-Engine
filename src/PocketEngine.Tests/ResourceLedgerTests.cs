using PocketEngine.Client.Core;

namespace PocketEngine.Tests;

/// <summary>
/// The client's resource ledger (Milestone 4 B5): one combined budget over every owner of client memory, owner caps inside it, idle memory
/// given back across owners, required charges that are always counted, and teardown back to zero. Portable: no window, no Avalonia.
/// </summary>
public static class ResourceLedgerTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Resource ledger (B5): reservations fit the owner's cap and the combined budget, and release back to zero", CheckReserveAndRelease);
        yield return ("Resource ledger (B5): a short budget asks the other owners for idle memory, cheapest to make again first, never the requester", CheckReclaim);
        yield return ("Resource ledger (B5): a required charge is always counted; an overdraft is counted only when the others cannot give back enough", CheckCharge);
        yield return ("Resource ledger (B5): peaks, denials, underflows and an unregistered reclaimer", CheckBookkeeping);
        yield return ("Resource ledger (B5): concurrent reservations and releases from several threads balance to zero", CheckConcurrent);
    }

    private static void CheckReserveAndRelease()
    {
        var ledger = new ResourceLedger(100, new Dictionary<ResourceOwner, long> { [ResourceOwner.TextCache] = 10 });
        Check.True(ledger.TryReserve(ResourceOwner.Artwork, 60));
        Check.True(ledger.TryReserve(ResourceOwner.PrintedBakes, 40), "exactly the budget fits");
        Check.False(ledger.TryReserve(ResourceOwner.CardParts, 1), "nothing more fits a full budget");
        Check.False(ledger.Fits(ResourceOwner.CardParts, 1));
        ledger.Release(ResourceOwner.Artwork, 60);
        Check.False(ledger.TryReserve(ResourceOwner.TextCache, 11), "an owner's cap holds inside a budget with room");
        Check.True(ledger.TryReserve(ResourceOwner.TextCache, 10));
        Check.Eq(50L, ledger.HeldBytes);
        ledger.Release(ResourceOwner.TextCache, 10); ledger.Release(ResourceOwner.PrintedBakes, 40);
        var done = ledger.Snapshot();
        Check.True(done.HeldBytes == 0 && done.Owners.All(o => o.HeldBytes == 0) && done.Underflows == 0, "teardown reaches zero for every owner");
        Check.Eq(100L, done.PeakBytes);
        Check.Eq(2, done.Denials);
    }

    private static void CheckReclaim()
    {
        var ledger = new ResourceLedger(100);
        var asked = new List<ResourceOwner>();
        ledger.TryReserve(ResourceOwner.Artwork, 30);
        ledger.TryReserve(ResourceOwner.PrintedBakes, 50);
        ledger.TryReserve(ResourceOwner.TextCache, 10);
        long idleArt = 30, idleText = 10;
        ledger.RegisterReclaimer(ResourceOwner.PrintedBakes, wanted => { asked.Add(ResourceOwner.PrintedBakes); return 0; });
        ledger.RegisterReclaimer(ResourceOwner.Artwork, wanted =>
        {
            asked.Add(ResourceOwner.Artwork);
            long give = Math.Min(wanted, idleArt); idleArt -= give; ledger.Release(ResourceOwner.Artwork, give); return give;
        });
        ledger.RegisterReclaimer(ResourceOwner.TextCache, wanted =>
        {
            asked.Add(ResourceOwner.TextCache);
            long give = idleText; idleText = 0; ledger.Release(ResourceOwner.TextCache, give); return give;
        });
        // 25 more for the parts: 10 free, the text cache gives 10, the artwork the last 5; the bakes are not asked.
        Check.True(ledger.TryReserve(ResourceOwner.CardParts, 25), "the others' idle memory makes room");
        Check.Seq(new[] { ResourceOwner.TextCache, ResourceOwner.Artwork }, asked, "cheapest first, and only until there is room");
        Check.Eq(25L, ledger.Held(ResourceOwner.Artwork));
        Check.Eq(100L, ledger.HeldBytes);
        var snapshot = ledger.Snapshot();
        Check.Eq(5L, snapshot[ResourceOwner.Artwork].ReclaimedBytes);
        Check.Eq(10L, snapshot[ResourceOwner.TextCache].ReclaimedBytes);

        asked.Clear();
        Check.False(ledger.TryReserve(ResourceOwner.Artwork, 30), "an owner is never asked to make room for itself, and the bakes give nothing");
        Check.Seq(new[] { ResourceOwner.TextCache, ResourceOwner.PrintedBakes }, asked);
        Check.Eq(25L, ledger.Held(ResourceOwner.Artwork), "a denial leaves what was held");
        Check.Eq(25L, ledger.ReclaimIdle(long.MaxValue), "asked to let go of everything idle, the artwork gives back the rest");
    }

    private static void CheckCharge()
    {
        var ledger = new ResourceLedger(100);
        ledger.TryReserve(ResourceOwner.PrintedBakes, 90);
        long idle = 40;
        ledger.RegisterReclaimer(ResourceOwner.PrintedBakes, wanted =>
        {
            long give = Math.Min(wanted, idle); idle -= give; ledger.Release(ResourceOwner.PrintedBakes, give); return give;
        });
        ledger.Charge(ResourceOwner.CardParts, 30);
        var first = ledger.Snapshot();
        Check.True(first.HeldBytes == 100 && first.Overdrafts == 0 && first[ResourceOwner.PrintedBakes].HeldBytes == 70, "idle bakes made room for the parts");
        ledger.Charge(ResourceOwner.CardParts, 50);
        var second = ledger.Snapshot();
        Check.Eq(130L, second.HeldBytes, "a required charge is counted even past the budget");
        Check.Eq(1, second[ResourceOwner.CardParts].Overdrafts);
        Check.Eq(80L, second[ResourceOwner.CardParts].HeldBytes);
        Check.Eq(0L, idle, "the bakes gave back all they held idle first");
        Check.False(ledger.TryReserve(ResourceOwner.Artwork, 1), "an overdrawn ledger denies what can wait");
        ledger.Release(ResourceOwner.CardParts, 80); ledger.Release(ResourceOwner.PrintedBakes, 50);
        Check.Eq(0L, ledger.HeldBytes);
    }

    private static void CheckBookkeeping()
    {
        var ledger = new ResourceLedger(50);
        int released = 0;
        ledger.Released += () => released++;
        ledger.TryReserve(ResourceOwner.Artwork, 40);
        ledger.Release(ResourceOwner.Artwork, 30);
        ledger.ResetPeaks();
        Check.Eq(10L, ledger.Snapshot().PeakBytes, "a reset peak starts from what is held");
        ledger.Release(ResourceOwner.Artwork, 20);
        var snapshot = ledger.Snapshot();
        Check.True(snapshot.Underflows == 1 && snapshot.HeldBytes == 0, "releasing more than held is counted and clamped");
        Check.Eq(2, released, "every release is announced");
        bool called = false;
        var registration = ledger.RegisterReclaimer(ResourceOwner.Artwork, _ => { called = true; return 0; });
        registration.Dispose(); registration.Dispose();
        ledger.TryReserve(ResourceOwner.PrintedBakes, 50);
        Check.False(ledger.TryReserve(ResourceOwner.CardParts, 1));
        Check.False(called, "an unregistered reclaimer is not asked");
        Check.Eq(long.MaxValue, ledger.Limit(ResourceOwner.CardParts), "an owner with no cap has only the budget");
        Check.Throws<ArgumentOutOfRangeException>(() => ledger.TryReserve(ResourceOwner.Artwork, -1));
        Check.Throws<ArgumentOutOfRangeException>(() => new ResourceLedger(0));
        ledger.SetBudget(60);
        Check.True(ledger.TryReserve(ResourceOwner.CardParts, 10) && ledger.BudgetBytes == 60, "a raised budget makes room");
        ledger.SetBudget(40);
        Check.True(ledger.HeldBytes == 60 && !ledger.Fits(ResourceOwner.Artwork, 1), "a lowered budget keeps what is held and lets nothing new in");
    }

    private static void CheckConcurrent()
    {
        var ledger = new ResourceLedger(1L << 40);
        var owners = Enum.GetValues<ResourceOwner>();
        Parallel.For(0, 8, worker =>
        {
            var owner = owners[worker % owners.Length];
            for (int i = 0; i < 2000; i++)
            {
                if (i % 2 == 0) { if (ledger.TryReserve(owner, 64)) ledger.Release(owner, 64); }
                else { ledger.Charge(owner, 32); ledger.Release(owner, 32); }
            }
        });
        var snapshot = ledger.Snapshot();
        Check.True(snapshot.HeldBytes == 0 && snapshot.Underflows == 0 && snapshot.Owners.All(o => o.HeldBytes == 0), "balanced to zero");
    }
}
