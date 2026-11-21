using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G5: `KnockoutDestination` ("put it into your hand instead of the discard pile") in a `knockedOut` Reaction, gated by the new event check `eventByAttack`.
/// Rescue Scarf, played as its real file: a Pokemon Knocked Out by an opponent's attack damage returns to the hand; any other Knockout, and a Pokemon with no Scarf, goes to the discard pile as always.
/// </summary>
public static class TrainerRescueScarfTests
{
    private const string Scarf = "A4:A4-155";

    private static World Table(int? handLimit = null) => new(db =>
    {
        LoadRealCards(db);
        var hit = new AttackDefinition { Id = "hit", Name = LocalizedText.FromPlainString("Hit"), Cost = new(), Damage = 50 };
        db.Add(World.Mon("Striker", "colorless", 100, new() { hit }));
        db.Add(World.Mon("Weakling", "colorless", 40));
    }, null, r => { if (handLimit != null) r.Hand = new HandConfig { MaxSize = handLimit.Value }; });

    /// <summary>p1 Striker attacks p2's Weakling (40 HP; a Scarf on it if asked); p2 has `bench` Benched Pokemon.</summary>
    private static (World w, CardInstance foe) Duel(bool scarf, int bench = 1, int? handLimit = null, Action<CardInstance>? tweak = null)
    {
        var w = Table(handLimit);
        Real(w, "p1", "t:Striker", "active");
        var foe = Real(w, "p2", "t:Weakling", "active");
        for (int i = 0; i < bench; i++) Real(w, "p2", "t:Weakling", "bench");
        for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Striker", "deck"); Real(w, "p2", "t:Weakling", "deck"); }
        foe.AttachedEnergy.Add("colorless");
        if (scarf) { var t = new CardInstance(w.Db.Get(Scarf).Key, "p2"); foe.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); }
        tweak?.Invoke(foe);
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return (w, foe);
    }

    private static bool In(IEnumerable<CardInstance> zone, string id) => zone.Any(c => c.InstanceId == id);

    private static string Load(string kind, string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "C-1", "name": "Card", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effect}} ], "text": { "en": "x" } } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }
    private const string ByAttack = "\"condition\": [ { \"check\": \"eventByAttack\" } ],";
    private static string Reaction(string on, string then, string cond = "") => $$"""{ "type": "Reaction", "on": "{{on}}", {{cond}} "then": [ {{then}} ] }""";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Rescue Scarf: Knocked Out by an attack, the Pokemon goes to the hand (same card), still scores the point; its Energy and the Scarf are discarded", () =>
        {
            var (w, foe) = Duel(scarf: true);
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.True(In(w.P2.Hand, foe.InstanceId), "in the hand"); Check.False(In(w.P2.Discard, foe.InstanceId), "not in the discard pile");
            Check.Eq(1, w.P1.Points, "the Knockout still counts");
            Check.Eq(1, w.P2.EnergyDiscard.Count, "its Energy was discarded"); Check.Eq(1, w.P2.Discard.Count(c => c.DefinitionKey == w.Db.Get(Scarf).Key), "the Scarf went to the discard pile");
            Check.Eq(1, w.Log("KnockedOutToHand").Count(), "an event says so");
            Check.Eq(foe.InstanceId, w.Log("KnockedOutToHand").Single().Payload["instanceId"]?.ToString(), "naming the Pokemon");
        });

        yield return ("Rescue Scarf: without the Scarf the same Knockout discards the Pokemon (control)", () =>
        {
            var (w, foe) = Duel(scarf: false);
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.True(In(w.P2.Discard, foe.InstanceId), "discarded"); Check.False(In(w.P2.Hand, foe.InstanceId), "not in hand"); Check.Eq(0, w.Log("KnockedOutToHand").Count());
        });

        yield return ("Rescue Scarf: Knocked Out by Poison (not an attack) the Pokemon is discarded", () =>
        {
            var (w, foe) = Duel(scarf: true, tweak: f => { f.Damage = 35; f.StatusConditions.Add(StatusCondition.Poisoned); });
            w.Engine.Act(new EndTurnAction("p1"));
            Check.True(In(w.P2.Discard, foe.InstanceId), "poison is not an attack: discarded"); Check.False(In(w.P2.Hand, foe.InstanceId), "not in hand");
            Check.Eq(1, w.P1.Points, "still a Knockout");
        });

        yield return ("Rescue Scarf: an evolved Pokemon comes back as every card it is made of", () =>
        {
            var (w, foe) = Duel(scarf: true, tweak: f => f.Under.Add(new CardRef("under-1", f.DefinitionKey)));
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.Eq(2, w.P2.Hand.Count(c => c.InstanceId == foe.InstanceId || c.InstanceId == "under-1"), "the Pokemon and the card under it");
            Check.Eq(0, w.P2.Discard.Count(c => c.InstanceId == foe.InstanceId || c.InstanceId == "under-1"), "neither in the discard pile");
        });

        yield return ("Rescue Scarf: with no room for all of it in the hand, the Pokemon is discarded instead", () =>
        {
            var (w, foe) = Duel(scarf: true, handLimit: 6, tweak: f => f.Under.Add(new CardRef("under-1", f.DefinitionKey)));
            while (w.P2.Hand.Count < 5) Real(w, "p2", "t:Weakling", "hand"); // exactly one free place under a limit of 6
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.True(In(w.P2.Discard, foe.InstanceId), "the whole stack (2 cards) does not fit the one free place of a 6-card hand: discarded"); Check.Eq(0, w.P2.Hand.Count(c => c.InstanceId == foe.InstanceId), "not half in the hand");
        });

        yield return ("Rescue Scarf: a Pokemon that is one card fits the one free place exactly", () =>
        {
            var (w, foe) = Duel(scarf: true, handLimit: 6);
            while (w.P2.Hand.Count < 5) Real(w, "p2", "t:Weakling", "hand");
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.True(In(w.P2.Hand, foe.InstanceId), "one card, one free place: in the hand"); Check.Eq(6, w.P2.Hand.Count, "the hand is exactly full");
        });

        yield return ("Rescue Scarf: saved while the new Active Pokemon is being chosen, the Pokemon is still in the hand afterwards", () =>
        {
            var (w, foe) = Duel(scarf: true, bench: 2);
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.True(w.S.PendingChoice != null, "p2 must promote");
            w.Engine.Load(w.Engine.Save());
            var q = w.S.PendingChoice!;
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForSelected(q.ContextId, new[] { new Candidate(q.Candidates!.First().Id) })));
            Check.True(In(w.P2.Hand, foe.InstanceId), "in the hand"); Check.True(w.P2.Active != null, "a replacement is Active");
        });

        yield return ("KnockoutDestination: only inside a `knockedOut` Reaction, only `destination: hand`; `eventByAttack` only inside a Reaction", () =>
        {
            var ok = """{ "type": "KnockoutDestination", "destination": "hand" }""";
            Check.Eq("", Load("tool", Reaction("knockedOut", ok, ByAttack)), "the Scarf shape loads");
            Check.True(Load("tool", Reaction("damaged", ok)).Contains("KnockoutDestination"), "on `damaged`: " + Load("tool", Reaction("damaged", ok)));
            Check.True(Load("item", ok).Contains("KnockoutDestination"), "outside a Reaction: " + Load("item", ok));
            Check.True(Load("tool", Reaction("knockedOut", """{ "type": "KnockoutDestination", "destination": "deck" }""")).Contains("destination"), "deck is refused");
            Check.True(Load("tool", Reaction("knockedOut", """{ "type": "KnockoutDestination" }""")).Contains("destination"), "no destination is refused");
            Check.True(Load("item", """{ "type": "Draw", "amount": 1, "condition": [ { "check": "eventByAttack" } ] }""").Length > 0, "an event check outside a Reaction is refused");
        });
    }
}
