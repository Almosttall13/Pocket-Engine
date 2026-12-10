using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The first-turn limits the engine reports (<see cref="RulesEngine.FirstTurnLimits"/>): read from the ruleset's `turn` block with the same checks that
/// enforce them, carried to every seat in <see cref="GameView.TurnLimits"/> and to the table as <c>TurnPresentation.FirstTurnLimits</c>, so a client
/// shows them instead of working them out.
/// </summary>
public static class FirstTurnLimitsTests
{
    private static string[] Codes(World w) => w.Engine.FirstTurnLimits().Select(l => l.Code).ToArray();

    private static void FirstTurnOf(World w, string player, int turnNumber)
    {
        w.S.TurnNumber = turnNumber; w.S.ActivePlayerId = player;
        w.S.Player(player).TurnsTaken = 1;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("First-turn limits: under pocket-v1 the first player's turn 1 has no Energy, no attack and no evolving; the second player's turn 2 only no evolving; turn 3 none", () =>
        {
            var w = new World();
            FirstTurnOf(w, "p1", 1);
            Check.Eq(string.Join(",", FirstTurnLimits.NoEnergy, FirstTurnLimits.NoAttack, FirstTurnLimits.NoEvolve), string.Join(",", Codes(w)));
            FirstTurnOf(w, "p2", 2);
            Check.Eq(FirstTurnLimits.NoEvolve, string.Join(",", Codes(w)));
            w.S.TurnNumber = 3; w.S.ActivePlayerId = "p1"; w.S.Player("p1").TurnsTaken = 2;
            Check.Eq(0, Codes(w).Length);
        });

        yield return ("First-turn limits: each comes from its own ruleset field, so a ruleset that allows a thing on turn 1 reports no limit for it", () =>
        {
            var open = new World(rules: r => { r.Turn.FirstTurnGeneratesEnergy = true; r.Turn.FirstPlayerCanAttack = true; r.Turn.CanEvolveOnOwnFirstTurn = true; });
            FirstTurnOf(open, "p1", 1);
            Check.Eq(0, Codes(open).Length);
            var noDraw = new World(rules: r => { r.Turn.FirstPlayerDrawsOnFirstTurn = false; r.Turn.FirstTurnGeneratesEnergy = true; r.Turn.FirstPlayerCanAttack = true; });
            FirstTurnOf(noDraw, "p1", 1);
            Check.Eq(string.Join(",", FirstTurnLimits.NoDraw, FirstTurnLimits.NoEvolve), string.Join(",", Codes(noDraw)));
        });

        yield return ("First-turn limits: what is reported is what is enforced: a reported no-attack is the attack's refusal, and a reported no-evolve leaves no evolve offer", () =>
        {
            var w = new World(db => db.Add(new CardDefinition
            {
                Id = "Hitter", Name = "Hitter", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = ["fire"], Attacks = [new AttackDefinition { Id = "free", Cost = [], Damage = 10 }] },
            }).Add(new CardDefinition
            {
                Id = "Grown", Name = "Grown", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition { Hp = 150, Stage = PokemonStage.Stage1, EvolvesFrom = "Hitter", Types = ["fire"] },
            }));
            w.Put("p1", "Hitter", "active"); w.Put("p2", "Water", "active"); w.Put("p1", "Grown", "hand");
            FirstTurnOf(w, "p1", 1);
            var limits = Codes(w);
            Check.True(limits.Contains(FirstTurnLimits.NoAttack) && limits.Contains(FirstTurnLimits.NoEvolve));
            Check.Eq(FirstTurnLimits.NoAttack, w.Engine.UnavailableMoves("p1").Single(m => m.Kind == MoveKind.Attack).Code);
            Check.False(w.Engine.GenerateLegalActions("p1").Any(a => a is PocketEngine.Actions.EvolvePokemonAction), "evolving is offered on a turn reported as no evolving");
            // A later turn of the same player: no limits, and both are offered again.
            w.S.TurnNumber = 3; w.S.Player("p1").TurnsTaken = 2;
            foreach (var p in w.S.Player("p1").AllBoardPokemon()) p.TurnPlayed = 0;
            Check.Eq(0, Codes(w).Length);
            Check.True(w.Engine.GenerateLegalActions("p1").Any(a => a is PocketEngine.Actions.AttackAction));
            Check.True(w.Engine.GenerateLegalActions("p1").Any(a => a is PocketEngine.Actions.EvolvePokemonAction));
        });

        yield return ("First-turn limits: every seat's view carries the active player's limits, and none outside a game in progress", () =>
        {
            var w = new World();
            FirstTurnOf(w, "p2", 2);
            foreach (var viewer in new[] { "p1", "p2" })
                Check.Eq(FirstTurnLimits.NoEvolve, string.Join(",", w.Engine.ViewFor(viewer).TurnLimits.Select(l => l.Code)));
            w.S.Status = GameStatus.Setup;
            Check.Eq(0, w.Engine.FirstTurnLimits().Count);
            Check.Eq(0, w.Engine.ViewFor("p1").TurnLimits.Count);
        });

        yield return ("First-turn limits: the projector carries each limit with its code and the App's words, and an unknown code with the engine's own message", () =>
        {
            var view = new GameView("limits", "A", GameStatus.InProgress, TurnPhase.Action, 1, "A", null, null, ["A", "B"], null,
                new Dictionary<string, PlayerView>
                {
                    ["A"] = new PlayerView("A", [EnergyType.Fire], 0, null, [], [], 0, 16, [], [], null, true, []),
                    ["B"] = new("B", [EnergyType.Water], 0, null, [], [], 4, 15, [], [], null, true, []),
                }, null)
            {
                TurnLimits = [new TurnLimitView(FirstTurnLimits.NoEvolve, "A player cannot evolve on their own first turn"), new TurnLimitView("SOMETHING_NEW", "A limit the App has no words for")],
            };
            var turn = new BattlefieldProjector(new CardDatabase(), 3).Project(new SeatUpdate(view, [], 0, null)).Turn;
            Check.Eq(2, turn.FirstTurnLimits.Length);
            Check.Eq((FirstTurnLimits.NoEvolve, "turn-limit.FIRST_TURN_NO_EVOLVE", "No evolving this turn."),
                (turn.FirstTurnLimits[0].Code, turn.FirstTurnLimits[0].Message.Key, turn.FirstTurnLimits[0].Text));
            Check.Eq(("SOMETHING_NEW", "A limit the App has no words for"), (turn.FirstTurnLimits[1].Code, turn.FirstTurnLimits[1].Text));
            Check.True(new BattlefieldProjector(new CardDatabase(), 3).Project(new SeatUpdate(view with { TurnLimits = [] }, [], 0, null)).Turn.FirstTurnLimits.IsEmpty);
        });
    }
}
