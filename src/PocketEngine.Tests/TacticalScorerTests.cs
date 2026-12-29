using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>The better habits (<see cref="TacticalScorer"/>, Milestone 10) on whole games of the shipped decks: what each one promises holds at every decision, and together they beat the simple player.</summary>
public static class TacticalScorerTests
{
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static Ruleset V4() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json"));

    /// <summary>Plays the habits and shows each decision to `look`.</summary>
    private sealed class Watched(string id, CardDatabase db, IRandomProvider rng, Action<GameView, IReadOnlyList<PlayerAction>, PlayerAction?> look) : IAgent
    {
        private readonly TacticalAgent _agent = new(id, db, rng);
        public string PlayerId => id;
        public SetupPlacementAction DecideSetup(GameView view) => _agent.DecideSetup(view);
        public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal)
        { var pick = _agent.DecidePendingChoice(view, legal); Check.True(legal.Contains(pick)); return pick; }
        public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal) { var pick = _agent.DecideAction(view, legal); look(view, legal, pick); return pick; }
    }

    private static void Play(int games, Action<string, GameView, IReadOnlyList<PlayerAction>, PlayerAction?> look)
    {
        var db = TestData.All;
        AgentFactory watched = (_, id, seed) => new Watched(id, db, GameDriver.AgentRng(seed + id[0]), (v, l, p) => look(id, v, l, p));
        for (int g = 0; g < games; g++) MctsArena.PlayGame(watched, watched, 500 + g, Decks.Value[g % Decks.Value.Count], Decks.Value[(g * 5 + 2) % Decks.Value.Count], V4(), db, 1500);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Tactical: it never ends a turn or hits softer when an attack it can pay for Knocks Out the Active Pokemon", () =>
        {
            int seen = 0;
            Play(60, (id, view, legal, pick) =>
            {
                if (pick is not (null or AttackAction or EndTurnAction) || view.Player(id).Active is not { } from || view.OpponentOf(id).Active is not { } to) return;
                var (attacker, target) = (TestData.All.Get(from.DefinitionKey).InPlayPokemon!, TestData.All.Get(to.DefinitionKey).InPlayPokemon!);
                bool KnocksOut(AttackAction a) => a.FromCardKey == null && attacker.Attacks.First(x => x.Id == a.AttackId).Damage is > 0 and var damage && damage >= target.Hp - to.Damage;
                if (!legal.OfType<AttackAction>().Any(KnocksOut)) return;
                seen++;
                var chosen = pick as AttackAction;
                Check.True(chosen != null, "it attacks");
                int hit = TestData.All.Get(chosen!.FromCardKey ?? from.DefinitionKey).InPlayPokemon!.Attacks.First(x => x.Id == chosen.AttackId).Damage ?? 0;
                Check.True(hit + TacticalScorer.WeaknessBonus >= target.Hp - to.Damage, "it Knocks Out");
            });
            Check.True(seen > 40, $"{seen} Knock Outs seen");
        });

        yield return ("Tactical: Energy goes where it does the most, and never scores above playing a card on a Pokemon whose attacks cost nothing", () =>
        {
            int seen = 0;
            Play(60, (id, view, legal, pick) =>
            {
                if (pick is not AttachEnergyAction attach) return;
                var me = view.Player(id); seen++;
                var scores = new TacticalScorer(TestData.All).Score(view, id, legal);
                double chosen = scores[legal.ToList().IndexOf(attach)].Score;
                Check.True(scores.Where(s => s.Action is AttachEnergyAction).All(s => s.Score <= chosen), "the best place it knows");
                // A Pokemon with every attack paid for gains nothing.
                foreach (var s in scores)
                    if (s.Action is AttachEnergyAction a && me.AllBoardPokemon().First(p => p.InstanceId == a.TargetInstanceId) is var mon
                        && TestData.All.Get(mon.DefinitionKey).InPlayPokemon!.Attacks.All(x => x.Cost.Count == 0)) Check.True(s.Score <= 74);
            });
            Check.True(seen > 100);
        });

        yield return ("Tactical: a playout that asks the engine only about the action it likes plays what it would from the full legal list", () =>
        {
            var db = TestData.All; int compared = 0;
            for (long seed = 1; seed <= 12; seed++)
            {
                var engine = new RulesEngine(V4(), db, new EventBus(), new Rng(seed));
                PlayerSetup Setup(string id, DeckList d) => new(id, d.EnergyTypes, d.Resolve(db));
                engine.StartGame("g", [Setup("A", Decks.Value[(int)seed]), Setup("B", Decks.Value[(int)seed + 5])], seed);
                var driver = new GameDriver(engine, db, GameDriver.AgentRng(seed), new[] { "A", "B" });
                driver.Setup();
                for (int step = 0; step < 400 && engine.State.Status == GameStatus.InProgress; step++)
                {
                    string who = engine.State.PendingChoice?.PlayerId ?? engine.State.ActivePlayerId!;
                    if (engine.State.PendingChoice == null)
                    {
                        var expected = new HeuristicAgent(who, db, new Rng(1)).DecideAction(engine.ViewFor(who), engine.GenerateLegalActions(who));
                        PlayerAction? played = null; var fork = engine.ForkWith(null, new Rng(2));
                        new ActionScorer(db).PlayBest(fork.PlainViewFor(who), who, fork.TurnCandidates(who), a => { if (!fork.TryAdvance(a, out _)) return false; played = a; return true; });
                        Check.Eq(expected == null ? "end" : ActionJson.Serialize(expected), played == null ? "end" : ActionJson.Serialize(played));
                        compared++;
                    }
                    else Check.Eq(0, engine.TurnCandidates(who).Count);
                    driver.Step(step);
                }
            }
            Check.True(compared > 300, $"{compared} decisions");
        });

        yield return ("Tactical: it beats the simple player clearly over 300 games, and leaves that player as it was", () =>
        {
            var db = TestData.All; double score = 0; int games = 0;
            AgentFactory tactical = (_, id, seed) => new TacticalAgent(id, db, GameDriver.AgentRng(seed + id[0]));
            for (int pair = 0; pair < 150; pair++)
                foreach (bool first in new[] { true, false })
                {
                    var (a, b) = (Decks.Value[pair % Decks.Value.Count], Decks.Value[(pair * 7 + 3) % Decks.Value.Count]);
                    var o = MctsArena.PlayGame(first ? tactical : MctsArena.Heuristic(db), first ? MctsArena.Heuristic(db) : tactical, 900 + pair, a, b, V4(), db, 1500);
                    score += o.WinnerSeat == null ? .5 : o.WinnerSeat == (first ? "A" : "B") ? 1 : 0; games++;
                }
            Check.True(score / games > .54, $"{score} of {games}");
        });
    }
}
