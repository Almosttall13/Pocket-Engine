using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G2b: a query may name several entity kinds (`"entity": ["tool", "card"]` over the zones `attached` and `stadium`), so
/// Field Blower ("a Tool from a Pokemon, or the Stadium in play") is ONE Discard and ONE question. Loaded (every refusal), round-tripped, and played as its real file.
/// </summary>
public static class TrainerFieldBlowerTests
{
    private const string Blower = "B3:B3-147";
    private static string Discard(string entity, string zone) =>
        $$"""{ "type": "Discard", "target": { "query": { "entity": {{entity}}, "zone": { "location": {{zone}} }, "owner": "any" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }""";

    private static string Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "C-1", "name": "Card", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effect}} ], "text": { "en": "x" } } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static World Table(bool myTool, bool foeTool, string? stadiumOwner)
    {
        var w = NewWorld(db =>
        {
            db.Add(new CardDefinition
            {
                Id = "Dummy", Name = "Dummy", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 1, Attacks = new(), Abilities = new() },
            });
            db.Add(new CardDefinition { Id = "Plain Stadium", Name = "Plain Stadium", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Stadium, Effects = new() } });
        });
        var me = Real(w, "p1", "t:Dummy", "active"); var foe = Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < 3; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        void Cape(CardInstance on, string owner) { var t = new CardInstance(w.Db.Get("A2:A2-147").Key, owner); on.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); }
        if (myTool) Cape(me, "p1"); if (foeTool) Cape(foe, "p2");
        if (stadiumOwner != null) w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "stad-1", OwnerId = stadiumOwner, DefinitionKey = w.Db.All().First(d => d.Name == "Plain Stadium").Key };
        return w;
    }

    private static CardInstance Ready(World w) { var c = Real(w, "p1", Blower, "hand"); w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; return c; }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Field Blower: the real card loads; entity lists round-trip through the writer", () =>
        {
            var w = Table(false, false, null);
            var spec = ((QueryTarget)w.Db.Get(Blower).Trainer!.Effects[0].Target!.Spec!).Query;
            Check.Eq(2, spec.Kinds.Count(), "two kinds");
            var json = TargetSpecWriter.WriteQuery(spec).ToJsonString();
            Check.True(json.Contains("\"entity\":[\"tool\",\"card\"]"), "written back as a list: " + json);
        });

        yield return ("Field Blower: loading refuses every other combination of kinds", () =>
        {
            Check.Eq("", Load(Discard("[\"tool\", \"card\"]", "[\"attached\", \"stadium\"]")), "the one allowed shape loads");
            void Refused(string name, string entity, string zone) =>
                Check.True(Load(Discard(entity, zone)).Contains("several entity kinds"), name + ": " + Load(Discard(entity, zone)));
            Refused("pokemon + tool", "[\"pokemon\", \"tool\"]", "[\"active\", \"attached\"]");
            Refused("card zones too wide (would search hands)", "[\"tool\", \"card\"]", "[\"attached\", \"stadium\", \"hand\"]");
            Refused("missing stadium zone", "[\"tool\", \"card\"]", "[\"attached\", \"hand\"]");
            Refused("duplicate kind", "[\"tool\", \"tool\"]", "[\"attached\", \"stadium\"]");
            Check.True(Load(Discard("[]", "\"attached\"")).Length > 0, "an empty list is refused");
            Check.True(Load(Discard("[\"tool\", \"nonsense\"]", "[\"attached\", \"stadium\"]")).Contains("unknown entity"), "unknown kind named");
        });

        yield return ("Field Blower: one question offers my Tool, their Tool and the Stadium; the Stadium alone is discarded when picked", () =>
        {
            var w = Table(true, true, "p2"); var card = Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            var q = w.S.PendingChoice!; Check.Eq(3, q.Candidates!.Count, "two Tools and the Stadium in one prompt");
            Check.Eq(1, q.MaxCount, "exactly one");
            var stadium = q.Candidates.Single(c => c.Id == CandidateIds.Card("stad-1"));
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(q.ContextId, new[] { new Candidate(stadium.Id) })));
            Check.True(w.S.StadiumInPlay == null, "the Stadium is gone");
            Check.Eq(1, w.P1.Active!.AttachedTools.Count, "my Tool stays"); Check.Eq(1, w.P2.Active!.AttachedTools.Count, "their Tool stays");
            Check.Eq(1, w.P2.Discard.Count, "the Stadium went to its owner's discard pile");
        });

        yield return ("Field Blower: picking a Tool discards that Tool, mine or theirs, and leaves the Stadium", () =>
        {
            foreach (var mine in new[] { true, false })
            {
                var w = Table(true, true, "p2"); var card = Ready(w);
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                var q = w.S.PendingChoice!;
                var host = mine ? w.P1.Active! : w.P2.Active!;
                var pick = q.Candidates!.Single(c => CandidateIds.TryToolCard(c.Id, out var h, out _) && h == host.InstanceId);
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(q.ContextId, new[] { new Candidate(pick.Id) })));
                Check.Eq(0, host.AttachedTools.Count, mine ? "my Tool is gone" : "their Tool is gone");
                Check.True(w.S.StadiumInPlay != null, "the Stadium stays");
            }
        });

        yield return ("Field Blower: with only one thing to discard the question still has one candidate; with nothing the card is played and does nothing", () =>
        {
            var w = Table(false, false, "p1"); var card = Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            if (w.S.PendingChoice is { } q) { Check.Eq(1, q.Candidates!.Count, "one candidate"); w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(q.ContextId, q.Candidates.Select(c => new Candidate(c.Id)).ToArray()))); }
            Check.True(w.S.StadiumInPlay == null, "the only target was discarded");

            var empty = Table(false, false, null); var c2 = Ready(empty);
            Check.True(empty.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == c2.InstanceId), "still offered with nothing to discard");
            empty.Engine.Act(new PlayTrainerAction("p1", c2.InstanceId));
            Check.True(empty.S.PendingChoice == null, "no question"); Check.Eq(1, empty.P1.Discard.Count, "the card itself is spent");
        });

        yield return ("Field Blower: saved at the question and resumed, the answer still works", () =>
        {
            var w = Table(true, false, "p2"); var card = Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            var json = w.Engine.Save();
            w.Engine.Load(json);
            var q = w.S.PendingChoice!; Check.Eq(2, q.Candidates!.Count);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(q.ContextId, new[] { new Candidate(CandidateIds.Card("stad-1")) })));
            Check.True(w.S.StadiumInPlay == null, "discarded after the reload");
        });
    }
}
