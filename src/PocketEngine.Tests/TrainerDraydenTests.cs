using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G6: `ExtraRandomPick` ("1 of your opponent's Pokemon is chosen 1 more time for the Draco Meteor attack"). Drayden leaves a timed tag on the player's team;
/// the random-with-replacement pick of the named attack reads it and picks that many more times. Played as the real file, with the real Dragonite (4 picks of 50 over the opponent's Pokemon).
/// </summary>
public static class TrainerDraydenTests
{
    private const string Drayden = "B4:B4-151", Dragonite = "A1:A1-185";

    private static (World w, CardInstance drayden, CardInstance foe) Table(bool play = true)
    {
        var w = new World(db => { LoadRealCards(db); db.Add(World.Mon("Wall", "colorless", 1000)); });
        var dragon = Real(w, "p1", Dragonite, "active", "water", "lightning", "fire", "fire");
        var foe = Real(w, "p2", "t:Wall", "active"); Real(w, "p2", "t:Wall", "bench");
        var d = Real(w, "p1", Drayden, "hand");
        for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Wall", "deck"); Real(w, "p2", "t:Wall", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        if (play) w.Engine.Act(new PlayTrainerAction("p1", d.InstanceId));
        return (w, d, foe);
    }

    private static int Hits(World w) => w.P2.AllBoardPokemon().Sum(p => p.Damage);

    private static string Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "C-1", "name": "Card", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ {{effect}} ], "text": { "en": "x" } } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Drayden: Draco Meteor chooses five times instead of four (5 x 50 = 250 damage in all)", () =>
        {
            var (w, _, _) = Table();
            w.Engine.Act(new AttackAction("p1", "draco-meteor"));
            Check.Eq(250, Hits(w), "five hits of 50");
        });

        yield return ("Drayden: without the Supporter Draco Meteor still picks four times", () =>
        {
            var (w, _, _) = Table(play: false);
            w.Engine.Act(new AttackAction("p1", "draco-meteor"));
            Check.Eq(200, Hits(w), "four hits of 50");
        });

        yield return ("Drayden: the extra pick is for this turn only - it is gone next turn, and the tag expires", () =>
        {
            var (w, _, _) = Table();
            Check.Eq(1, w.P1.TeamExtraPicks.Count);
            w.S.TurnNumber++; // a later turn
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new AttackAction("p1", "draco-meteor"));
            Check.Eq(200, Hits(w), "back to four");
        });

        yield return ("Drayden: only the named attack - another attack's random pick is not changed (a tag for another id adds nothing)", () =>
        {
            var (w, _, _) = Table(play: false);
            w.P1.TeamExtraPicks.Add(new ModifierTag { Amount = 1, AttackId = "something-else", ValidAtTurnNumber = w.S.TurnNumber });
            w.Engine.Act(new AttackAction("p1", "draco-meteor"));
            Check.Eq(200, Hits(w), "unchanged");
        });

        yield return ("Drayden: the opponent's Dragonite does not get the player's extra pick", () =>
        {
            var (w, _, _) = Table(play: false);
            w.P2.TeamExtraPicks.Add(new ModifierTag { Amount = 1, AttackId = "draco-meteor", ValidAtTurnNumber = w.S.TurnNumber });
            w.Engine.Act(new AttackAction("p1", "draco-meteor"));
            Check.Eq(200, Hits(w), "the tag belongs to the other player");
        });

        yield return ("Drayden: two Draydens in one turn are not possible, but two tags add up", () =>
        {
            var (w, _, _) = Table();
            w.P1.TeamExtraPicks.Add(new ModifierTag { Amount = 2, AttackId = "draco-meteor", ValidAtTurnNumber = w.S.TurnNumber });
            w.Engine.Act(new AttackAction("p1", "draco-meteor"));
            Check.Eq(350, Hits(w), "four + one + two = seven hits");
        });

        yield return ("Drayden: the tag survives a save and load, and an empty list is not written", () =>
        {
            var (w, _, _) = Table();
            var json = w.Engine.Save();
            Check.True(json.Contains("TeamExtraPicks"), "written while there is one");
            w.Engine.Load(json);
            Check.Eq(1, w.P1.TeamExtraPicks.Count);
            w.Engine.Act(new AttackAction("p1", "draco-meteor"));
            Check.Eq(250, Hits(w), "still five picks after a reload");
            var (w2, _, _) = Table(play: false);
            Check.False(w2.Engine.Save().Contains("TeamExtraPicks"), "nothing written when there is none");
        });

        yield return ("ExtraRandomPick: load-time checks", () =>
        {
            Check.Eq("", Load("""{ "type": "ExtraRandomPick", "attackId": "a", "amount": 1, "duration": "thisTurn" }"""));
            Check.True(Load("""{ "type": "ExtraRandomPick", "amount": 1 }""").Contains("attackId"), "needs an attack");
            Check.True(Load("""{ "type": "ExtraRandomPick", "attackId": "a" }""").Contains("amount"), "needs an amount");
            Check.True(Load("""{ "type": "ExtraRandomPick", "attackId": "a", "amount": 0 }""").Contains("amount"), "1 or more");
            Check.True(Load("""{ "type": "ExtraRandomPick", "attackId": "a", "amount": 1, "duration": "permanent" }""").Contains("thisTurn"), "this turn only");
        });
    }
}
