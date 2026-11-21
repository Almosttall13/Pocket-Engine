using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Triggered abilities (onBench / onEvolve): played through the real engine from real JSON cards. The offer is a yes/no choice raised by the action that put the Pokemon into play; "yes"
/// runs the ability like an activated one (choices inside it pause and resume), "no" does nothing; it is offered only when it could do something, never activated by hand, and survives a
/// save/load at either question.
/// </summary>
public static class TriggeredAbilityTests
{
    private const string BenchChoose1 = """{ "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";

    private static string Mon(string id, string stage, string? evolvesFrom, string abilities) => $$"""
        { "id": "{{id}}", "name": "{{id}}", "cardType": "pokemon", "pokemon": { "stage": "{{stage}}", {{(evolvesFrom == null ? "" : $"\"evolvesFrom\": \"{evolvesFrom}\",")}} "hp": 100, "types": ["fire"], "weakness": "water", "retreatCost": 1, "attacks": [], "abilities": [ {{abilities}} ] } }
        """;

    private static string Ability(string trigger, string effects, string extra = "") => $$"""{ "id": "go", "name": { "en": "Go" }, "trigger": "{{trigger}}", {{extra}} "effects": [ {{effects}} ], "text": { "en": "x" } }""";

    private static string SetJson(params string[] cards) => $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{string.Join(",", cards)}} ] }""";

    private const string ActiveSpotOnly = "\"condition\": [ { \"subject\": \"self\", \"check\": \"zone\", \"value\": \"active\" } ],";

    private static string Cards() => SetJson(
        Mon("Pip", "basic", null, Ability("onBench", """{ "type": "Draw", "amount": 1 }""")),
        Mon("Pop", "stage1", "Pip", Ability("onEvolve", $$"""{ "type": "Heal", "amount": 60, "target": {{BenchChoose1}} }""")),
        Mon("Gate", "stage1", "Pip", Ability("onEvolve", """{ "type": "Draw", "amount": 1 }""", ActiveSpotOnly)));

    private static string? TryLoad(string json)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, json);
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    internal static World Table(string? json = null) => new(db =>
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, json ?? Cards());
        try { db.LoadSetFile(path); } finally { File.Delete(path); }
    });

    internal static CardInstance InHand(World w, string name)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, "p1");
        w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
        return c;
    }

    private static CardInstance Place(World w, string name, string zone)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, "p1");
        if (zone == "active") w.P1.Active = c; else w.P1.Bench.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }

    internal static void Stock(World w, int n) { for (var i = 0; i < n; i++) w.P1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p1")); w.Engine.RebaselineInvariants(); }

    private static PlayerAction Answer(World w, string option) => new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, option));

    private static PlayerAction PickPokemon(World w, CardInstance pick) => new SubmitChoiceAction("p1", new ChoiceResponse
    {
        ContextId = w.S.PendingChoice!.ContextId, Selected = new List<Candidate> { new(CandidateIds.Pokemon(pick.InstanceId)) },
    });

    public static void RegisterAll()
    {
        Test("trigger: a Pokemon played from hand onto the Bench offers its onBench ability; yes uses it, no does not", () =>
        {
            foreach (var (answer, drawn) in new[] { (RulesEngine.ConfirmYes, 1), (RulesEngine.ConfirmNo, 0) })
            {
                var w = Table();
                w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
                Place(w, "Fire", "bench");
                Stock(w, 3);
                var pip = InHand(w, "Pip");
                var before = w.P1.Hand.Count;
                w.Engine.Act(new PlayBasicPokemonAction("p1", pip.InstanceId));
                Assert.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "the offer is a confirm choice");
                Assert.Equal("p1", w.S.PendingChoice!.PlayerId);
                Assert.True(w.S.PendingChoice.Prompt!.Contains("Go"), "the prompt names the ability: " + w.S.PendingChoice.Prompt);
                Assert.Equal(before - 1, w.P1.Hand.Count, "nothing happens before the answer");
                w.Engine.Act(Answer(w, answer));
                Assert.True(w.S.PendingChoice == null, "answered");
                Assert.Equal(before - 1 + drawn, w.P1.Hand.Count, $"answer '{answer}'");
            }
        });

        Test("trigger: an offer is not a legal action to ignore, and a wrong answer is refused without changing anything", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active"); Stock(w, 2);
            var pip = InHand(w, "Pip");
            w.Engine.Act(new PlayBasicPokemonAction("p1", pip.InstanceId));
            Check.Throws<RuleViolation>(() => w.Engine.Act(Answer(w, "maybe")));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttachEnergyAction("p1", pip.InstanceId)));
            var legal = w.Engine.GenerateLegalActions(w.S, "p1").OfType<SubmitChoiceAction>().Select(a => a.Response.GetInstanceIds().Single()).OrderBy(x => x).ToList();
            Assert.Equal("no,yes", string.Join(",", legal), "exactly the two answers are legal");
        });

        Test("trigger: onEvolve - yes, then the ability's own choice is asked and answered like any other", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var pip = Place(w, "Pip", "bench");
            var hurt = Place(w, "Fire", "bench"); hurt.Damage = 80;
            var pop = InHand(w, "Pop");
            w.Engine.Act(new EvolvePokemonAction("p1", pip.InstanceId, pop.InstanceId));
            Assert.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind });
            w.Engine.Act(Answer(w, RulesEngine.ConfirmYes));
            Assert.True(w.S.PendingChoice is { Kind: "select" }, "now the heal target is asked");
            w.Engine.Act(PickPokemon(w, hurt));
            Assert.True(w.S.PendingChoice == null);
            Assert.Equal(20, hurt.Damage, "80 - 60");
        });

        Test("trigger: declining the offer skips the inner choice entirely", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var pip = Place(w, "Pip", "bench"); var hurt = Place(w, "Fire", "bench"); hurt.Damage = 80;
            var pop = InHand(w, "Pop");
            w.Engine.Act(new EvolvePokemonAction("p1", pip.InstanceId, pop.InstanceId));
            w.Engine.Act(Answer(w, RulesEngine.ConfirmNo));
            Assert.True(w.S.PendingChoice == null);
            Assert.Equal(80, hurt.Damage);
        });

        Test("trigger: an ability whose own condition fails at that moment is not offered at all", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active"); Stock(w, 2);
            var pip = Place(w, "Pip", "bench");           // Gate wants to be in the Active Spot: it evolves on the Bench
            var gate = InHand(w, "Gate");
            w.Engine.Act(new EvolvePokemonAction("p1", pip.InstanceId, gate.InstanceId));
            Assert.True(w.S.PendingChoice == null, "no question is asked");

            var w2 = Table();
            w2.Put("p2", "Fire", "active"); Stock(w2, 2);
            var pip2 = Place(w2, "Pip", "active");        // the same card evolving in the Active Spot is offered
            var gate2 = InHand(w2, "Gate");
            w2.Engine.Act(new EvolvePokemonAction("p1", pip2.InstanceId, gate2.InstanceId));
            Assert.True(w2.S.PendingChoice is { Kind: RulesEngine.ConfirmKind });
        });

        Test("trigger: a triggered ability can never be activated by hand", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active"); Stock(w, 2);
            var pip = Place(w, "Pip", "bench");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", pip.InstanceId, "go")));
            Assert.False(w.Engine.GenerateLegalActions(w.S, "p1").OfType<UseAbilityAction>().Any(), "not even listed as a legal action");
        });

        Test("trigger: a game saved at the offer, and again at the ability's own choice, finishes identically elsewhere", () =>
        {
            var w = Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var pip = Place(w, "Pip", "bench"); var hurt = Place(w, "Fire", "bench"); hurt.Damage = 80;
            var pop = InHand(w, "Pop");
            w.Engine.Act(new EvolvePokemonAction("p1", pip.InstanceId, pop.InstanceId));

            var atOffer = Table(); atOffer.Engine.Load(w.Engine.Save());
            Assert.True(atOffer.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "still asking after Load");
            atOffer.Engine.Act(Answer(atOffer, RulesEngine.ConfirmYes));

            var atChoice = Table(); atChoice.Engine.Load(atOffer.Engine.Save());
            Assert.True(atChoice.S.PendingChoice is { Kind: "select" }, "still asking which Pokemon after Load");
            var hurtThere = atChoice.P1.Bench.First(c => c.Damage == 80);
            atChoice.Engine.Act(PickPokemon(atChoice, hurtThere));
            Assert.Equal(20, hurtThere.Damage);
        });

        Test("trigger: the loader refuses a trigger it does not know, a passive triggered ability, and one with no effects", () =>
        {
            string Card(string ability) => SetJson(Mon("Bad", "basic", null, ability));
            Assert.True(TryLoad(Card(Ability("onEvolve", """{ "type": "Draw", "amount": 1 }"""))) == null, "a valid one loads");
            var unknown = TryLoad(Card(Ability("onTuesday", """{ "type": "Draw", "amount": 1 }""")));
            Assert.True(unknown != null && unknown.Contains("onTuesday") && unknown.Contains("onEvolve"), "unknown trigger: " + unknown);
            var passive = TryLoad(Card(Ability("onBench", """{ "type": "Draw", "amount": 1 }""", "\"usage\": \"passive\",")));
            Assert.True(passive != null && passive.Contains("passive"), "passive + trigger: " + passive);
            var none = TryLoad(Card(Ability("onBench", "")));
            Assert.True(none != null && none.Contains("at least one effect"), "no effects: " + none);
        });

        // ------------------------------------------------------------------ docs/examples/triggers.json
        World ExampleTable() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "triggers.json")));
        CardInstance Mine(World w, string name, string zone, bool hand = false)
        {
            var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, "p1");
            if (hand) w.P1.Hand.Add(c); else if (zone == "active") w.P1.Active = c; else w.P1.Bench.Add(c);
            w.Engine.RebaselineInvariants();
            return c;
        }

        Test("trigger examples: Chorus Hound heals a chosen Water Pokemon when it evolves, if you say yes", () =>
        {
            var w = ExampleTable();
            w.Put("p2", "Fire", "active");
            var pup = Mine(w, "Chorus Pup", "bench"); var other = Mine(w, "Chorus Pup", "active"); other.Damage = 50;
            var hound = Mine(w, "Chorus Hound", "", hand: true);
            w.Engine.Act(new EvolvePokemonAction("p1", pup.InstanceId, hound.InstanceId));
            w.Engine.Act(Answer(w, RulesEngine.ConfirmYes));
            Assert.True(w.S.PendingChoice is { Kind: "select" }, "which Water Pokemon?");
            w.Engine.Act(PickPokemon(w, other));
            Assert.Equal(0, other.Damage, "healed (60 of 50)");
        });

        Test("trigger examples: Gale Roamer switches out the opponent's Active; the OPPONENT chooses the replacement", () =>
        {
            var w = ExampleTable();
            w.Put("p1", "Fire", "active");
            var oldActive = w.Put("p2", "Fire", "active"); var b1 = w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            var roamer = Mine(w, "Gale Roamer", "", hand: true);
            w.Engine.Act(new PlayBasicPokemonAction("p1", roamer.InstanceId));
            w.Engine.Act(Answer(w, RulesEngine.ConfirmYes));
            Assert.Equal("p2", w.S.PendingChoice!.PlayerId, "the opponent is asked");
            w.Engine.Act(new SubmitChoiceAction("p2", new ChoiceResponse { ContextId = w.S.PendingChoice.ContextId, Selected = new List<Candidate> { new(CandidateIds.Pokemon(b1.InstanceId)) } }));
            Assert.Equal(b1.InstanceId, w.P2.Active!.InstanceId);
            Assert.True(w.P2.Bench.Any(c => c.InstanceId == oldActive.InstanceId), "the old Active went to the Bench");
        });

        Test("trigger examples: Night Nurse heals itself at the end of its owner's turn", () =>
        {
            var w = ExampleTable();
            var nurse = Mine(w, "Night Nurse", "active"); nurse.Damage = 50;
            w.Put("p2", "Fire", "active");
            for (var i = 0; i < 3; i++) { w.P1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p1")); w.P2.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p2")); }
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(30, nurse.Damage);
        });

        Test("trigger: a Pokemon that comes into the Active Spot because there was none is not 'put onto the Bench'", () =>
        {
            var w = Table();
            w.Put("p2", "Fire", "active"); Stock(w, 2);
            w.P1.Active = null;
            var pip = InHand(w, "Pip");
            w.Engine.Act(new PlayBasicPokemonAction("p1", pip.InstanceId));
            Assert.True(w.S.PendingChoice == null, "no offer");
        });
    }
}
