using System.Globalization;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// An effect whose `energyType` is a keyword ("random", "all", "any") must still report Energy the table can name. Giratina ex's Dragon Impact (C1-101), Miraidon ex's
/// Legendary Drive (B3a-019) and Team Rocket's Raticate ex's Thieving Incisors (B4A-059) used to put the keyword itself on EnergyDiscarded / EnergyMoved; the Battle Log
/// read it as an Energy type, threw, and the table stopped on the frame before the move (the "freeze" on Android). Each card is played through the real engine here and its
/// events are handed to the same MatchHistory the table builds its frame from.
/// </summary>
public static class EnergyKeywordHistoryTests
{
    private const string Giratina = "C1:C1-101", Miraidon = "B3a:B3a-019", Rattata = "B4A:B4A-058", Raticate = "B4A:B4A-059";

    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
    private static void Ready(World w) { w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; }
    private static void Yes(World w) => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, RulesEngine.ConfirmYes)));

    /// <summary>Every Energy event the engine emitted names a real Energy type or none, and the Battle Log words all of them without throwing.</summary>
    private static IReadOnlyList<string> LogOf(World w)
    {
        var events = w.Events.GetLogFor("p1");
        foreach (var e in events)
        {
            string? type = e.Data switch { EnergyDiscarded d => d.EnergyType, EnergyMoved m => m.EnergyType, EnergyAttached a => a.EnergyType, _ => null };
            Check.True(type == null || EnergyTypes.IsKnown(type), $"{e.Type} names '{type}', which is not an Energy type");
        }
        var history = new MatchHistory(w.Db, CultureInfo.GetCultureInfo("en"));
        history.Add(new SeatUpdate(w.Engine.ViewFor("p1"), events, w.Events.Count, null), 1);
        return history.Entries;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Giratina ex Dragon Impact: the 2 random Energy it discards reach the Battle Log by type", () =>
        {
            var w = Table();
            Real(w, "p1", Giratina, "active", "grass", "psychic", "colorless", "colorless");
            Real(w, "p2", "t:Dummy", "active");
            Ready(w);
            w.Engine.Act(new AttackAction("p1", "dragon-impact"));
            var lines = LogOf(w);
            Check.True(lines.Any(l => l.Contains("lost 2") || l.Contains("lost 1")), string.Join(" | ", lines));
        });

        yield return ("Miraidon ex Legendary Drive: moving all your Energy reaches the Battle Log", () =>
        {
            var w = Table();
            var active = Real(w, "p1", "t:Dummy", "active", "lightning", "lightning");
            Real(w, "p1", "t:Dummy", "bench", "fire");
            Real(w, "p2", "t:Dummy", "active");
            var mon = Real(w, "p1", Miraidon, "hand");
            Ready(w);
            w.Engine.Act(new PlayBasicPokemonAction("p1", mon.InstanceId));
            Yes(w);
            Check.Eq(3, mon.AttachedEnergy.Count, "all three Energy moved");
            var lines = LogOf(w);
            Check.True(lines.Count(l => l.Contains("moved")) >= 1, string.Join(" | ", lines));
        });

        yield return ("Team Rocket's Raticate ex Thieving Incisors: the random Energy it takes reaches the Battle Log by type", () =>
        {
            var w = Table();
            var me = Real(w, "p1", Rattata, "active");
            var foe = Real(w, "p2", "t:Dummy", "active", "fire", "water");
            me.TurnPlayed = 1; w.S.TurnNumber = 3;
            var evolution = Real(w, "p1", Raticate, "hand");
            Ready(w);
            w.Engine.Act(new EvolvePokemonAction("p1", me.InstanceId, evolution.InstanceId));
            Yes(w);
            Check.Eq(1, foe.AttachedEnergy.Count, "one Energy left the opponent's Active");
            var lines = LogOf(w);
            Check.True(lines.Any(l => l.Contains("moved 1 Fire") || l.Contains("moved 1 Water")), string.Join(" | ", lines));
        });

        yield return ("the Battle Log never throws on an Energy word that is not a type: it leaves the type out", () =>
        {
            foreach (var word in new[] { "random", "all", "any", "banana" })
            {
                var w = Table();
                var mon = Real(w, "p1", "t:Dummy", "active");
                w.Events.Emit(new EnergyDiscarded("p1", mon.InstanceId, word, 2));
                w.Events.Emit(new EnergyMoved("p1", mon.InstanceId, word, 2));
                var history = new MatchHistory(w.Db, CultureInfo.GetCultureInfo("en"));
                history.Add(new SeatUpdate(w.Engine.ViewFor("p1"), w.Events.GetLogFor("p1"), w.Events.Count, null), 1);
                Check.True(history.Entries.Any(l => l.Contains("lost 2 Energy")), string.Join(" | ", history.Entries));
                Check.True(history.Entries.Any(l => l.Contains("moved 2 Energy")), string.Join(" | ", history.Entries));
            }
        });
    }
}
