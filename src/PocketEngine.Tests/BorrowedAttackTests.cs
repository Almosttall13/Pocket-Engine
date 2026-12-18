using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Presentation;
using static PocketEngine.Tests.InformationAndBoardCardTests;

namespace PocketEngine.Tests;

/// <summary>
/// Issue 110: the attacks a Pokémon may use from the cards it evolved from (Memory Light on it, Celebi's Time Recall on the Bench) reach the table. The engine already
/// offered them; the board only drew the attacks printed on the Pokémon's own card, so the offers had no row to sit on. Now the view lists them with their live values
/// (<see cref="AttackValuesView.FromCardKey"/>), refusals name them, and the projector gives each a row of its own that its offer binds to.
/// </summary>
public static class BorrowedAttackTests
{
    private const string Larvitar = "C1:C1-075", Pupitar = "C1:C1-076", MegaTyranitar = "C1:C1-085", Celebi = "B3:B3-004", MemoryLight = "A4a:A4a-068";

    /// <summary>The issue's board: Larvitar evolved into Pupitar (and, with `mega`, into Mega Tyranitar ex) as p1's Active, with the given Darkness Energy.</summary>
    private static (World, CardInstance) Line(bool mega, int energy)
    {
        var w = W();
        var mon = Put(w, "p1", Larvitar, "active", Enumerable.Repeat("darkness", energy).ToArray());
        mon.Evolve(new CardInstance(Pupitar, "p1"));
        if (mega) mon.Evolve(new CardInstance(MegaTyranitar, "p1"));
        Put(w, "p2", "t:Blob", "active");
        w.Engine.RebaselineInvariants();
        return (w, mon);
    }

    private static string[] Offered(World w) =>
        w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Select(a => a.AttackId + "@" + (a.FromCardKey ?? "own")).ToArray();

    private static (CardFacePresentation Face, DecisionPresentation Decision) Project(World w)
    {
        var view = w.Engine.ViewFor("p1");
        var decision = new LocalDecision(new DecisionToken(new SessionId(1), 1, "p1"), new DecisionRequest(DecisionKind.Action, view, w.Engine.GenerateLegalActions(w.S, "p1")))
        {
            Unavailable = w.Engine.UnavailableMoves("p1"),
        };
        var projected = new BattlefieldProjector(w.Db, 3).Project(new SeatUpdate(view, [], 0, decision));
        return (projected.Player.Active.Pokemon!.Face!, projected.Decision!);
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Issue 110: Memory Light on Pupitar - the view lists Larvitar's Bite after Amass, and the table gets a row for it that the offer binds to", () =>
        {
            var (w, pupitar) = Line(mega: false, energy: 1);
            pupitar.AttachTool(MemoryLight); w.Engine.RebaselineInvariants();
            Check.Seq(new[] { "amass@own", "bite@" + Larvitar }, Offered(w));

            var live = w.Engine.ViewFor("p1").Player("p1").Active!.Attacks;
            Check.Seq(new[] { "amass", "bite" }, live.Select(a => a.AttackId));
            Check.Eq(null, live[0].FromCardKey);
            Check.Eq(Larvitar, live[1].FromCardKey);
            Check.Eq(20, live[1].Damage);

            var (face, decision) = Project(w);
            Check.Seq(new[] { "attack:amass" }, face.Attacks.Select(r => r.Id), "the printed face keeps only Pupitar's own attack");
            var bite = face.GrantedAttacks.Single();
            Check.Eq(CardRowPresentation.AttackRowId("bite", Larvitar), bite.Id);
            Check.Eq("Bite", bite.Name); Check.Eq("Larvitar", bite.FromName); Check.Eq(Larvitar, bite.FromCardKey); Check.Eq(20, bite.ShownDamage);
            var offer = decision.Actions.Single(a => a.Role == ActionRole.Attack && a.DisplayRowId == bite.Id);
            Check.Eq("colorless", offer.EnergyCost);
            Check.Eq(1, decision.Actions.Count(a => a.DisplayRowId == "attack:amass"), "Amass keeps its own row");
        });

        yield return ("Issue 110: Memory Light on Mega Tyranitar ex - Pupitar's Amass and Larvitar's Bite are offered and drawn after Crushing Rampage, the most recent form first", () =>
        {
            var (w, tyranitar) = Line(mega: true, energy: 4);
            tyranitar.AttachTool(MemoryLight); w.Engine.RebaselineInvariants();
            Check.Seq(new[] { "crushing-rampage@own", "amass@" + Pupitar, "bite@" + Larvitar }, Offered(w));
            var (face, decision) = Project(w);
            Check.Seq(new[] { "attack:crushing-rampage" }, face.Attacks.Select(r => r.Id));
            Check.Seq(new[] { ("Amass", "Pupitar"), ("Bite", "Larvitar") }, face.GrantedAttacks.Select(r => (r.Name, r.FromName!)));
            foreach (var row in face.GrantedAttacks) Check.Eq(1, decision.Actions.Count(a => a.DisplayRowId == row.Id), row.Id);
        });

        yield return ("Issue 110: Celebi's Time Recall from the Bench gives an evolved Active the same rows, with no Tool on it; without Celebi there are none", () =>
        {
            var (w, tyranitar) = Line(mega: true, energy: 4);
            Check.True(Project(w).Face.GrantedAttacks.IsEmpty, "nothing grants them yet");
            Put(w, "p1", Celebi, "bench");
            Check.Seq(new[] { "crushing-rampage@own", "amass@" + Pupitar, "bite@" + Larvitar }, Offered(w));
            var (face, decision) = Project(w);
            Check.Seq(new[] { "Amass", "Bite" }, face.GrantedAttacks.Select(r => r.Name));
            foreach (var row in face.GrantedAttacks) Check.Eq(1, decision.Actions.Count(a => a.DisplayRowId == row.Id), row.Id);
            // The opponent's Celebi grants nothing: only the owner's Pokémon borrow.
            var (w2, _) = Line(mega: true, energy: 4);
            Put(w2, "p2", Celebi, "bench");
            Check.True(Project(w2).Face.GrantedAttacks.IsEmpty);
        });

        yield return ("Issue 110: a borrowed attack the Pokémon cannot pay is still drawn, unavailable, with the engine's NOT_ENOUGH_ENERGY on its own row", () =>
        {
            var w = W(); var egg = Put(w, "p1", "t:Egg", "active", "water"); egg.Evolve(new CardInstance(K("Hatchling"), "p1"));
            Put(w, "p2", "t:Blob", "active"); egg.AttachTool(MemoryLight); w.Engine.RebaselineInvariants();
            var refused = w.Engine.UnavailableMoves("p1").Single(m => m.Kind == MoveKind.Attack);
            Check.Eq(("egg-hit", K("Egg"), "NOT_ENOUGH_ENERGY"), (refused.MoveId, refused.FromCardKey, refused.Code));
            var (face, decision) = Project(w);
            var eggHit = face.GrantedAttacks.Single();
            Check.False(decision.Actions.Any(a => a.DisplayRowId == eggHit.Id), "no offer for it");
            Check.Eq(("attack:" + K("Egg") + "/egg-hit", "NOT_ENOUGH_ENERGY"), (decision.Unavailable.Single(u => u.RowId.StartsWith("attack:")).RowId, decision.Unavailable.Single(u => u.RowId.StartsWith("attack:")).Code));
        });

        yield return ("Issue 110: a borrowed attack resolves as printed on the card it comes from - Swift's \"isn't affected by effects on the opponent's Active\" still holds", () =>
        {
            var w = W(db => db.Add(new CardDefinition
            {
                Id = "Grown", Name = "Grown", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition
                {
                    Hp = 120, Stage = PokemonStage.Stage1, EvolvesFrom = "Ledian", Types = new() { "grass" },
                    Attacks = new() { new AttackDefinition { Id = "swift", Name = LocalizedText.FromPlainString("Plain Swift"), Cost = new() { "colorless" }, Damage = 40 } },
                },
            }));
            var ledian = Put(w, "p1", "B2:B2-002", "active", "grass"); ledian.Evolve(new CardInstance(K("Grown"), "p1"));
            var foe = Put(w, "p2", "t:Blob", "active"); foe.IncomingDamageModifiers.Add(new ModifierTag { Amount = -20, Permanent = true });
            ledian.AttachTool(MemoryLight); w.Engine.RebaselineInvariants();
            w.Engine.Act(new AttackAction("p1", "swift", null, "B2:B2-002"));
            Check.Eq(40, foe.Damage, "Ledian's Swift ignores the -20, even used by the Pokémon that evolved from it");
        });

        yield return ("Issue 110: a borrowed attack's row id never collides with an own attack of the same id", () =>
        {
            var w = W(db => db.Add(new CardDefinition
            {
                Id = "Twin", Name = "Twin", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition
                {
                    Hp = 90, Stage = PokemonStage.Stage1, EvolvesFrom = "Egg", Types = new() { "fire" },
                    Attacks = new() { new AttackDefinition { Id = "egg-hit", Name = LocalizedText.FromPlainString("Egg Hit"), Cost = new() { "fire" }, Damage = 40 } },
                },
            }));
            var egg = Put(w, "p1", "t:Egg", "active", "fire"); egg.Evolve(new CardInstance(K("Twin"), "p1"));
            Put(w, "p2", "t:Blob", "active"); egg.AttachTool(MemoryLight); w.Engine.RebaselineInvariants();
            var (face, decision) = Project(w);
            Check.Eq("attack:egg-hit", face.Attacks.Single().Id);
            Check.Eq("attack:" + K("Egg") + "/egg-hit", face.GrantedAttacks.Single().Id);
            Check.Eq(40, face.Attacks.Single().ShownDamage); Check.Eq(10, face.GrantedAttacks.Single().ShownDamage, "each row reads its own live values");
            Check.Eq(1, decision.Actions.Count(a => a.DisplayRowId == face.Attacks.Single().Id));
            Check.Eq(1, decision.Actions.Count(a => a.DisplayRowId == face.GrantedAttacks.Single().Id));
        });
    }
}
