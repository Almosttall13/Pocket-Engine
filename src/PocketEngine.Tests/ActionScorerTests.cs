using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The heuristic's priority list now lives in <see cref="ActionScorer"/>. The one thing that must not move is what <see cref="HeuristicAgent"/> plays: the golden logs depend on it.
/// So the old implementation is kept here word for word as an oracle, and the new one is held to it at every decision of many real games.
/// </summary>
public static class ActionScorerTests
{
    /// <summary>`HeuristicAgent.DecideAction` as it was before the scorer was extracted (copied from the repository history, not rewritten), with the one change made on purpose since: an Ability that ends the turn
    /// (Giratina ex) comes after everything else. Random decks met no such card until the 2026-12-30 prints changed which cards each seed draws.</summary>
    private static PlayerAction? Legacy(CardDatabase cardDB, string playerId, GameView view, IReadOnlyList<PlayerAction> legal)
    {
        var player = view.Player(playerId);

        T? FirstOf<T>() where T : PlayerAction => legal.OfType<T>().FirstOrDefault();
        string TrainerName(PlayTrainerAction a) => cardDB.Get(player.Hand.First(c => c.InstanceId == a.HandCardInstanceId).DefinitionKey).Name;
        string TrainerKind(PlayTrainerAction a) => cardDB.Get(player.Hand.First(c => c.InstanceId == a.HandCardInstanceId).DefinitionKey).Trainer?.Kind.Wire() ?? "";

        if (FirstOf<PlayBasicPokemonAction>() is { } playBasic) return playBasic;
        if (FirstOf<EvolvePokemonAction>() is { } evolve) return evolve;
        UseAbilityAction? OnceEachTurn(bool endsTurn) => legal.OfType<UseAbilityAction>().FirstOrDefault(a =>
            player.AllBoardPokemon().FirstOrDefault(p => p.InstanceId == a.SourceInstanceId) is { } holder
            && cardDB.Get(holder.DefinitionKey).InPlayPokemon?.Abilities.FirstOrDefault(x => x.Id == a.AbilityId) is { Usage: AbilityUsage.OnceEachTurn } ability
            && cardDB.Registries.Effects.EndsTurn(ability.Effects) == endsTurn);
        var onceEachTurn = OnceEachTurn(endsTurn: false);
        if (onceEachTurn != null) return onceEachTurn;
        if (FirstOf<AttachEnergyAction>() is { } attach) return attach;
        var trainerActions = legal.OfType<PlayTrainerAction>().ToList();
        if (trainerActions.FirstOrDefault(a => TrainerKind(a) == "supporter") is { } supporter) return supporter;
        var potion = trainerActions.FirstOrDefault(a => TrainerName(a) == "Potion");
        if (potion != null && player.Active?.Damage > 0)
            return potion with { Choice = new ChoiceData { TargetInstanceId = player.Active.InstanceId } };
        if (trainerActions.FirstOrDefault(a => TrainerKind(a) == "item") is { } item) return item;
        var attackOptions = legal.OfType<AttackAction>().ToList();
        if (attackOptions.Count > 0 && player.Active != null)
        {
            int DamageOf(AttackAction a) => cardDB.Get(a.FromCardKey ?? player.Active.DefinitionKey).InPlayPokemon!.Attacks.First(def => def.Id == a.AttackId).Damage ?? 0;
            var best = attackOptions.OrderByDescending(DamageOf).First();
            return best;
        }
        return OnceEachTurn(endsTurn: true);
    }

    private static string Wire(PlayerAction? a) => a == null ? "(end turn)" : ActionJson.Serialize(a);

    /// <summary>Plays at random, and at every action decision checks the scorer's agent against the oracle and the scorer against its own contract.</summary>
    private sealed class CheckingAgent : IAgent
    {
        private readonly CardDatabase _db; private readonly UniformRandomAgent _random; private readonly HeuristicAgent _heuristic; private readonly ActionScorer _scorer;
        public int Compared; public readonly Dictionary<string, int> Seen;
        public string PlayerId { get; }

        public CheckingAgent(string id, CardDatabase db, IRandomProvider rng, Dictionary<string, int> seen)
        {
            PlayerId = id; _db = db; _random = new UniformRandomAgent(id, db, rng); _heuristic = new HeuristicAgent(id, db, new Rng(1)); _scorer = new ActionScorer(db); Seen = seen;
        }

        public SetupPlacementAction DecideSetup(GameView view) => _random.DecideSetup(view);
        public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal) => _random.DecidePendingChoice(view, legal);

        public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
        {
            var expected = Legacy(_db, PlayerId, view, legal);
            var actual = _heuristic.DecideAction(view, legal);
            Check.Eq(Wire(expected), Wire(actual), $"the heuristic's decision changed ({legal.Count} legal actions)");
            Compared++;
            string kind = expected == null ? "end turn" : expected.GetType().Name;
            Seen[kind] = Seen.GetValueOrDefault(kind) + 1;

            // The scorer's own contract.
            var scored = _scorer.Score(view, PlayerId, legal);
            Check.Eq(legal.Count, scored.Length);
            for (int i = 0; i < legal.Count; i++)
            {
                Check.True(ReferenceEquals(scored[i].Action, legal[i]), "scores come back in the order given");
                var s = scored[i];
                if (s.Tier == ActionTier.Attack) Check.True(s.Score >= 30 && s.Score < 31 && s.InHeuristic);
                else Check.Eq((double)(int)s.Tier, s.Score);
                Check.True((s.Tier is ActionTier.EndTurn or ActionTier.Other) != s.InHeuristic, "the tiers the heuristic lists are exactly the ones above end-turn");
                Check.True(s.Tier != ActionTier.EndTurn || legal[i] is EndTurnAction);
            }
            Check.Seq(scored.Select(x => x.Score), _scorer.Score(view, PlayerId, legal).Select(x => x.Score), "scoring is repeatable");
            return _random.DecideAction(view, legal);
        }
    }


    /// <summary>Plays at random and examines every pending choice and every action decision it is handed with the scorer's choice scoring and priors.</summary>
    private sealed class ProbeAgent : IAgent
    {
        private readonly CardDatabase _db; private readonly UniformRandomAgent _random; private readonly ActionScorer _scorer;
        public readonly Dictionary<string, int> Cases;
        public string PlayerId { get; }

        public ProbeAgent(string id, CardDatabase db, IRandomProvider rng, Dictionary<string, int> cases)
        {
            PlayerId = id; _db = db; _random = new UniformRandomAgent(id, db, rng); _scorer = new ActionScorer(db); Cases = cases;
        }

        private void Count(string what) => Cases[what] = Cases.GetValueOrDefault(what) + 1;

        public SetupPlacementAction DecideSetup(GameView view) => _random.DecideSetup(view);

        public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal)
        {
            var pending = view.PendingChoice!; var me = view.Player(PlayerId);
            var scores = _scorer.ScoreChoices(view, PlayerId, legal);
            Check.Eq(legal.Count, scores.Length);
            Check.Seq(scores, _scorer.ScoreChoices(view, PlayerId, legal), "choice scoring is repeatable");
            Check.True(scores.All(double.IsFinite));
            var priors = _scorer.Priors(view, PlayerId, legal.Cast<PlayerAction>().ToList(), 20);
            Check.True(Math.Abs(priors.Sum() - 1) < 1e-9 && priors.All(p => p > 0), "priors are a probability for every answer");
            for (int i = 0; i < legal.Count; i++)
                for (int j = 0; j < legal.Count; j++)
                {
                    if (scores[i] == scores[j]) Check.True(Math.Abs(priors[i] - priors[j]) < 1e-12, "equal scores, equal priors");
                    else if (scores[i] > scores[j]) Check.True(priors[i] > priors[j], "a better answer has the higher prior");
                }
            if (scores.Distinct().Count() == 1) Count("choice: answers not told apart");

            if (pending.Kind == ChoiceKind.Confirm)
            {
                Count("choice: confirm");
                for (int i = 0; i < legal.Count; i++)
                    Check.Eq(legal[i].Response.GetInstanceIds().First() == RulesEngine.ConfirmYes ? 1.0 : 0.0, scores[i], "yes is worth 1, no 0");
            }
            else if (pending.Kind is ChoiceKind.Select or ChoiceKind.Instance && legal.All(a => a.Response.GetInstanceIds().Count == 1))
            {
                var picked = legal.Select(a => view.Players.Values.SelectMany(pl => pl.AllBoardPokemon()).FirstOrDefault(c => c.InstanceId == a.Response.GetInstanceIds()[0])).ToList();
                if (picked.All(c => c != null) && me.Active == null && picked.All(c => c!.OwnerId == PlayerId))
                {
                    // A promotion: the best-scored answer is a Pokemon with the most Energy, and among those the most HP left.
                    Count("choice: promotion");
                    int Hp(CardView c) => _db.Get(c.DefinitionKey).InPlayPokemon!.Hp - c.Damage;
                    int best = Array.IndexOf(scores, scores.Max());
                    int maxEnergy = picked.Max(c => c!.AttachedEnergy.Count);
                    Check.Eq(maxEnergy, picked[best]!.AttachedEnergy.Count, "promote a Pokemon with the most Energy");
                    Check.Eq(picked.Where(c => c!.AttachedEnergy.Count == maxEnergy).Max(c => Hp(c!)), Hp(picked[best]!), "and of those the most HP left");
                }
                else if (picked.All(c => c != null) && picked.All(c => c!.OwnerId != PlayerId))
                {
                    // Targets on the other side: the weakest first.
                    Count("choice: opposing target");
                    int Hp(CardView c) => _db.Get(c.DefinitionKey).InPlayPokemon!.Hp - c.Damage;
                    int best = Array.IndexOf(scores, scores.Max());
                    Check.Eq(picked.Min(c => Hp(c!)), Hp(picked[best]!), "target the weakest");
                }
            }
            return _random.DecidePendingChoice(view, legal);
        }

        public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal)
        {
            var scored = _scorer.Score(view, PlayerId, legal);
            var cold = _scorer.Priors(view, PlayerId, legal, 10); var hot = _scorer.Priors(view, PlayerId, legal, 40);
            Check.True(Math.Abs(cold.Sum() - 1) < 1e-9 && Math.Abs(hot.Sum() - 1) < 1e-9 && cold.All(p => p > 0));
            int basic = legal.ToList().FindIndex(a => a is PlayBasicPokemonAction), end = legal.ToList().FindIndex(a => a is EndTurnAction);
            if (basic >= 0 && end >= 0) { Check.True(cold[basic] > cold[end] * 100, "playing a Basic is far preferred to ending the turn"); Count("action: basic vs end turn"); }
            if (scored.Select(x => x.Score).Distinct().Count() > 1)
            {
                double Entropy(double[] p) => -p.Sum(x => x * Math.Log(x));
                Check.True(Entropy(hot) > Entropy(cold), "a higher temperature is flatter");
                Count("action: temperature");
            }
            int order = 0;
            for (int i = 0; i < legal.Count; i++) for (int j = 0; j < legal.Count; j++) if (scored[i].Score > scored[j].Score) { Check.True(cold[i] > cold[j]); order++; }
            if (order > 0) Count("action: ordered");
            return _random.DecideAction(view, legal);
        }
    }

    private static int PlayChecked(CardDatabase db, Ruleset rules, long seed, List<PlayerSetup> setups, Dictionary<string, int> seen)
    {
        var engine = new RulesEngine(rules, db, new EventBus(), new Rng(seed)) { VerifyInvariants = false };
        engine.StartGame("g", setups, seed);
        var rng = new Rng(seed ^ 0x5eed);
        var agents = new[] { new CheckingAgent("A", db, rng, seen), new CheckingAgent("B", db, rng, seen) };
        var driver = new GameDriver(engine, agents);
        driver.Setup();
        driver.Run(500);
        return agents.Sum(a => a.Compared);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("ActionScorer: the heuristic plays what it played before the scorer existed, at every decision of 90 real games", () =>
        {
            var db = TestData.All; var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));
            var seen = new Dictionary<string, int>(); int compared = 0;
            // Random decks from the whole card pool (every kind of action turns up), then the six real decks against each other.
            for (long seed = 1; seed <= 60; seed++)
            {
                PlayerSetup Setup(string id, int n) { var (cards, energy) = NonInterferenceTests.RandomDeck(new Rng(seed * 101 + n), db); return new(id, energy, cards); }
                compared += PlayChecked(db, rules, seed, new() { Setup("A", 1), Setup("B", 2) }, seen);
            }
            var decks = Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
            for (int i = 0; i < 30; i++)
            {
                var (da, dbk) = (decks[i % decks.Count], decks[(i * 5 + 1) % decks.Count]);
                compared += PlayChecked(db, rules, 1000 + i, new() { new("A", da.EnergyTypes, da.Resolve(db)), new("B", dbk.EnergyTypes, dbk.Resolve(db)) }, seen);
            }
            Check.True(compared > 5000, $"enough decisions compared: {compared}");
            foreach (var kind in new[] { "PlayBasicPokemonAction", "EvolvePokemonAction", "UseAbilityAction", "AttachEnergyAction", "PlayTrainerAction", "AttackAction", "end turn" })
                Check.True(seen.GetValueOrDefault(kind) > 0, $"the oracle never chose {kind} in {compared} decisions: {string.Join(", ", seen.Select(kv => kv.Key + "=" + kv.Value))}");
        });
        yield return ("ActionScorer: choice scores promote the Pokemon with the most Energy, target the weakest, say yes; priors are probabilities that follow the scores", () =>
        {
            var db = TestData.All; var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));
            var cases = new Dictionary<string, int>();
            for (long seed = 1; seed <= 300; seed++) // random decks from the whole card pool: 150 games stopped meeting an opposing-target choice once the C2 review-needed cards joined the pool
            {
                PlayerSetup Setup(string id, int n) { var (cards, energy) = NonInterferenceTests.RandomDeck(new Rng(seed * 77 + n), db); return new(id, energy, cards); }
                var engine = new RulesEngine(rules, db, new EventBus(), new Rng(seed)) { VerifyInvariants = false };
                engine.StartGame("g", new() { Setup("A", 1), Setup("B", 2) }, seed);
                var rng = new Rng(seed ^ 0xbeef);
                var driver = new GameDriver(engine, new[] { new ProbeAgent("A", db, rng, cases), new ProbeAgent("B", db, rng, cases) });
                driver.Setup(); driver.Run(500);
            }
            foreach (var needed in new[] { "choice: promotion", "choice: opposing target", "choice: answers not told apart", "action: basic vs end turn", "action: temperature", "action: ordered" })
                Check.True(cases.GetValueOrDefault(needed) > 0, $"never met: {needed} ({string.Join(", ", cases.Select(kv => kv.Key + "=" + kv.Value))})");
        });
        yield return ("ActionScorer: the offer of a triggered ability is answered yes over no, by score and by prior", () =>
        {
            var w = TriggeredAbilityTests.Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var bench = new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p1"); w.P1.Bench.Add(bench); w.Engine.RebaselineInvariants();
            TriggeredAbilityTests.Stock(w, 3);
            var pip = TriggeredAbilityTests.InHand(w, "Pip");
            w.Engine.Act(new PlayBasicPokemonAction("p1", pip.InstanceId));
            Check.True(w.S.PendingChoice is { Kind: RulesEngine.ConfirmKind }, "the table is at the offer");
            var legal = w.Engine.GenerateLegalActions(w.S, "p1").OfType<SubmitChoiceAction>().ToList();
            Check.Eq(2, legal.Count);
            var scorer = new ActionScorer(w.Db); var view = w.Engine.ViewFor("p1");
            var scores = scorer.ScoreChoices(view, "p1", legal);
            int yes = legal.FindIndex(a => a.Response.GetInstanceIds().Single() == RulesEngine.ConfirmYes), no = 1 - yes;
            Check.Eq(1.0, scores[yes]); Check.Eq(0.0, scores[no]);
            var priors = scorer.Priors(view, "p1", legal.Cast<PlayerAction>().ToList(), 20);
            Check.True(priors[yes] > 0.9 && Math.Abs(priors.Sum() - 1) < 1e-12, $"yes is strongly preferred: {priors[yes]:P1}");
        });
    }
}
