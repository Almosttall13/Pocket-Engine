using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// What a client asks to explain its controls: every way a retreat can be paid (<see cref="RulesEngine.RetreatPayments"/>), so the player picks which Energy to
/// discard, and why a printed move is unavailable (<see cref="RulesEngine.UnavailableMoves"/>), with the refusal's stable code. Both read the same admission as
/// <see cref="RulesEngine.WouldAdmit"/>; the projector carries them to the table as <c>ActionPresentation.EnergyToDiscard</c> and <c>DecisionPresentation.Unavailable</c>.
/// </summary>
public static class MoveAvailabilityTests
{
    private static CardDefinition Retreater(string name, int retreatCost, params AttackDefinition[] attacks) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = ["fire"], Attacks = attacks.ToList(), RetreatCost = retreatCost },
    };

    private static string Key(IEnumerable<string> payment) => string.Join("+", payment.OrderBy(t => t, StringComparer.Ordinal));

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Move availability: a retreat cost of 1 over Fire and Water can be paid two ways, the generator's own payment first, each admitted", () =>
        {
            var w = new World(db => db.Add(Retreater("Runner", 1)));
            w.Put("p1", "Runner", "active", "fire", "water");
            w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "active");
            var payments = w.Engine.RetreatPayments("p1");
            Check.Eq(2, payments.Count);
            var generated = w.Engine.GenerateLegalActions("p1").OfType<RetreatAction>().Single();
            Check.Eq(Key(generated.EnergyToDiscard!), Key(payments[0]), "the canonical payment comes first");
            Check.Eq("fire|water", string.Join("|", payments.Select(Key).OrderBy(k => k, StringComparer.Ordinal)));
            foreach (var payment in payments)
                Check.True(w.Engine.WouldAdmit(generated with { EnergyToDiscard = payment.ToArray() }, out var why), $"payment {Key(payment)} refused: {why}");
        });

        yield return ("Move availability: a retreat cost of 2 over Fire, Fire and Water has two distinct payments; a free retreat has one, paying nothing", () =>
        {
            var w = new World(db => db.Add(Retreater("Runner", 2)).Add(Retreater("Free", 0)));
            w.Put("p1", "Runner", "active", "fire", "fire", "water");
            w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "active");
            Check.Eq("fire+fire|fire+water", string.Join("|", w.Engine.RetreatPayments("p1").Select(Key).OrderBy(k => k, StringComparer.Ordinal)));

            var free = new World(db => db.Add(Retreater("Free", 0)));
            free.Put("p1", "Free", "active", "fire", "water");
            free.Put("p1", "Water", "bench"); free.Put("p2", "Water", "active");
            var only = free.Engine.RetreatPayments("p1");
            Check.Eq(1, only.Count);
            Check.Eq(0, only[0].Count);
        });

        yield return ("Move availability: a Pokemon that cannot pay has no payments, and its retreat is unavailable with RETREAT_COST", () =>
        {
            var w = new World(db => db.Add(Retreater("Runner", 2)));
            w.Put("p1", "Runner", "active", "fire");
            w.Put("p1", "Water", "bench"); w.Put("p2", "Water", "active");
            Check.Eq(0, w.Engine.RetreatPayments("p1").Count);
            var retreat = w.Engine.UnavailableMoves("p1").Single(m => m.Kind == MoveKind.Retreat);
            Check.Eq("RETREAT_COST", retreat.Code);
            Check.Eq(w.P1.Active!.InstanceId, retreat.SourceInstanceId);
        });

        yield return ("Move availability: an attack short of Energy is NOT_ENOUGH_ENERGY, an affordable one is left out, and an empty Bench is RETREAT_NO_BENCH", () =>
        {
            var w = new World(db => db.Add(Retreater("Runner", 1,
                new AttackDefinition { Id = "cheap", Cost = ["fire"], Damage = 10 }, new AttackDefinition { Id = "dear", Cost = ["fire", "fire", "fire"], Damage = 90 })));
            w.Put("p1", "Runner", "active", "fire"); w.Put("p2", "Water", "active");
            var moves = w.Engine.UnavailableMoves("p1");
            Check.Eq("NOT_ENOUGH_ENERGY", moves.Single(m => m.Kind == MoveKind.Attack && m.MoveId == "dear").Code);
            Check.False(moves.Any(m => m.MoveId == "cheap"), "an admitted attack is not listed");
            Check.Eq("RETREAT_NO_BENCH", moves.Single(m => m.Kind == MoveKind.Retreat).Code);
        });

        yield return ("Move availability: Asleep blocks attack and retreat with ASLEEP_OR_PARALYZED; after a retreat it is ALREADY_RETREATED", () =>
        {
            var w = new World(db => db.Add(Retreater("Runner", 0, new AttackDefinition { Id = "cheap", Cost = [], Damage = 10 })));
            var runner = w.Put("p1", "Runner", "active");
            w.Put("p1", "Runner", "bench"); w.Put("p2", "Water", "active");
            runner.StatusConditions.Add(StatusCondition.Asleep);
            var asleep = w.Engine.UnavailableMoves("p1");
            Check.Eq("ASLEEP_OR_PARALYZED", asleep.Single(m => m.Kind == MoveKind.Attack).Code);
            Check.Eq("ASLEEP_OR_PARALYZED", asleep.Single(m => m.Kind == MoveKind.Retreat).Code);

            runner.StatusConditions.Clear();
            w.Engine.Act(w.Engine.GenerateLegalActions("p1").OfType<RetreatAction>().First());
            Check.Eq("ALREADY_RETREATED", w.Engine.UnavailableMoves("p1").Single(m => m.Kind == MoveKind.Retreat).Code);
        });

        yield return ("Move availability: on the first player's first turn the attack is FIRST_TURN_NO_ATTACK; off turn every move says NOT_YOUR_TURN", () =>
        {
            var w = new World(db => db.Add(Retreater("Runner", 1, new AttackDefinition { Id = "cheap", Cost = [], Damage = 10 })));
            w.Put("p1", "Runner", "active"); w.Put("p2", "Water", "active");
            w.S.TurnNumber = 1;
            Check.Eq("FIRST_TURN_NO_ATTACK", w.Engine.UnavailableMoves("p1").Single(m => m.Kind == MoveKind.Attack).Code);
            var offTurn = w.Engine.UnavailableMoves("p2");
            Check.Eq("NOT_YOUR_TURN", offTurn.Single(m => m.Kind == MoveKind.Retreat).Code);
            Check.True(offTurn.All(m => m.Code == "NOT_YOUR_TURN"), "off turn every move is refused as not this player's turn");
        });

        yield return ("Move availability: the projector carries each retreat's payment and each unavailable row with its code and English text", () =>
        {
            var cards = new CardDatabase().Add(Retreater("Sample", 1, new AttackDefinition { Id = "hit", Cost = ["fire", "fire"] }));
            string key = K("Sample");
            var active = new CardView("active", key, "A", 0, [EnergyType.Fire, EnergyType.Water], [], [], []) { MaxHp = 100 };
            var benched = new CardView("benched", key, "A", 0, [], [], [], []) { MaxHp = 100 };
            var view = new GameView("availability", "A", GameStatus.InProgress, TurnPhase.Action, 3, "A", null, null, ["A", "B"], null,
                new Dictionary<string, PlayerView>
                {
                    ["A"] = new PlayerView("A", [EnergyType.Fire], 0, active, [benched], [], 0, 16, [], [], null, true, []),
                    ["B"] = new("B", [EnergyType.Water], 0, null, [], [], 4, 15, [], [], null, true, []),
                }, null);
            var decision = new LocalDecision(new DecisionToken(new SessionId(1), 5, "A"), new DecisionRequest(DecisionKind.Action, view,
                [new RetreatAction("A", "benched", ["fire"]), new RetreatAction("A", "benched", ["water"]), new EndTurnAction("A")]))
            {
                Unavailable = [new UnavailableMove("active", MoveKind.Attack, "hit", "NOT_ENOUGH_ENERGY", "Not enough Energy attached for attack"),
                    new UnavailableMove("active", MoveKind.Ability, "odd", "SOMETHING_NEW", "A reason the App has no words for")],
            };
            var projected = new BattlefieldProjector(cards, 3).Project(new SeatUpdate(view, [], 0, decision)).Decision!;
            var retreats = projected.Actions.Where(a => a.Role == PocketEngine.Presentation.ActionRole.Retreat).ToArray();
            Check.Eq(2, retreats.Length);
            Check.Eq(PocketEngine.Presentation.EnergyType.Fire, retreats[0].EnergyToDiscard.Single());
            Check.Eq(PocketEngine.Presentation.EnergyType.Water, retreats[1].EnergyToDiscard.Single());
            Check.True(projected.Actions.Single(a => a.Role == PocketEngine.Presentation.ActionRole.EndTurn).EnergyToDiscard.IsEmpty);

            Check.Eq(2, projected.Unavailable.Length);
            var attack = projected.Unavailable[0];
            Check.Eq(("active", "attack:hit", "NOT_ENOUGH_ENERGY"), (attack.CardId, attack.RowId, attack.Code));
            Check.Eq("Not enough Energy attached.", attack.Text);
            var unknown = projected.Unavailable[1];
            Check.Eq(("ability:odd", "SOMETHING_NEW", "unavailable.other"), (unknown.RowId, unknown.Code, unknown.Message.Key));
            Check.Eq("A reason the App has no words for", unknown.Text);
        });
    }
}
