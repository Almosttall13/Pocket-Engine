using System.Text.Json;
using PocketEngine.Events;

namespace PocketEngine.Tests;

public static class EventBusTests
{
    private static EventBus Bus(int n)
    {
        var bus = new EventBus();
        for (int i = 0; i < n; i++) bus.Emit(new Mulligan("p1", i));
        return bus;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("EventBus: Count and GetLogSince give the log's size and tail without copying the whole log", () =>
        {
            var bus = Bus(5);
            Check.Eq(5, bus.Count);
            Check.Seq(new[] { 3, 4 }, bus.GetLogSince(3).Select(e => e.Seq));
            Check.Eq(5, bus.GetLogSince(0).Count);
            Check.Eq(0, bus.GetLogSince(5).Count); Check.Eq(0, bus.GetLogSince(99).Count);
            Check.Throws<ArgumentOutOfRangeException>(() => bus.GetLogSince(-1));
            int before = bus.Count; bus.Emit(new TurnEnded("p1"));
            Check.Seq(new[] { "TurnEnded" }, bus.GetLogSince(before).Select(e => e.Type));
        });

        yield return ("EventBus: GetLog and GetLogSince are snapshots - events emitted afterwards do not appear in them", () =>
        {
            var bus = Bus(3);
            var all = bus.GetLog(); var tail = bus.GetLogSince(1);
            bus.Emit(new TurnEnded("p1"));
            Check.Eq(3, all.Count); Check.Eq(2, tail.Count); Check.Eq(4, bus.Count);
        });

        yield return ("EventBus: events carry nothing from the wall clock - the same emissions, at different moments, serialize identically", () =>
        {
            var first = Bus(4); Thread.Sleep(15); var second = Bus(4);
            Check.Eq(JsonSerializer.Serialize(first.GetLog()), JsonSerializer.Serialize(second.GetLog()));
        });
    }
}
