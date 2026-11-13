using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// Which deck pairings the arena plays. The original seed-derived pairing reaches only three of the fifteen unordered pairs of six decks and never a mirror
/// (docs/simulation-baselines.md): the first test pins that so nobody mistakes the old numbers for a field-wide result; the others test the explicit-matchup mode that replaces it for real measurement.
/// </summary>
public static class ArenaMatchupTests
{
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Arena matchups: the legacy pairing reaches 3 of the 15 unordered pairs of 6 decks, never a mirror, whatever the seed", () =>
        {
            var seen = new HashSet<(int, int)>();
            for (long s = 0; s < 600; s++)
            {
                var m = ArenaPairing.Legacy(s, 6);
                Check.True(m.DeckA != m.DeckB, $"seed {s} would be a mirror");
                seen.Add((Math.Min(m.DeckA, m.DeckB), Math.Max(m.DeckA, m.DeckB)));
                Check.Eq(ArenaPairing.Legacy(s % 6, 6), m, "the pairing depends on the seed modulo the deck count alone");
            }
            Check.Eq(3, seen.Count, "unordered pairs reached");
            Check.Eq(3, ArenaPairing.LegacyCoverage(0, 600, 6).Count);
        });

        yield return ("Arena matchups: AllOrdered lists every ordered pair once, mirrors included", () =>
        {
            var all = ArenaPairing.AllOrdered(6);
            Check.Eq(36, all.Count);
            Check.Eq(36, all.Distinct().Count());
            Check.Eq(6, all.Count(m => m.DeckA == m.DeckB));
        });

        yield return ("Arena matchups: the shipped decks are the six the baseline page describes", () =>
            Check.Eq(6, Decks.Value.Count, "docs/simulation-baselines.md describes 6 decks; update it when decks are added"));

        yield return ("Arena matchups: PlayMatchups plays the decks it was given, each pair in both seats, and the same games on any number of threads", () =>
        {
            var db = TestData.All; var rules = World.LoadRuleset();
            var (h, u) = (MctsArena.Heuristic(db), MctsArena.UniformRandom(db));
            var list = new[] { new ArenaMatchup(2, 2), new ArenaMatchup(0, 5) };
            var one = MctsArena.PlayMatchups(h, u, list, 3, 11, rules, db, Decks.Value, maxSteps: 400, parallelGames: 1);
            var many = MctsArena.PlayMatchups(h, u, list, 3, 11, rules, db, Decks.Value, maxSteps: 400, parallelGames: 4);
            Check.Eq(12, one.Games.Count);
            Check.Seq(one.Games, many.Games);
            Check.Eq((one.Total.Wins, one.Total.Losses, one.Total.Draws), (many.Total.Wins, many.Total.Losses, many.Total.Draws));
            Check.Eq(one.Total.Games, one.Games.Count);
            for (int i = 0; i < one.Games.Count; i++)
            {
                var g = one.Games[i];
                Check.Eq(i / 6, g.Matchup);
                Check.Eq(list[g.Matchup].DeckA, g.DeckA);
                Check.Eq(list[g.Matchup].DeckB, g.DeckB);
                Check.Eq(i % 2 == 0, g.ChallengerIsA, "a pair is two games, challenger in seat A then in seat B");
            }
            Check.Eq(6, one.Games.Count(g => g.DeckA == g.DeckB), "the mirror matchup was played");
        });

        yield return ("Arena matchups: a matchup's games do not depend on the other matchups in the run", () =>
        {
            var db = TestData.All; var rules = World.LoadRuleset();
            var (h, u) = (MctsArena.Heuristic(db), MctsArena.UniformRandom(db));
            var first = MctsArena.PlayMatchups(h, u, new[] { new ArenaMatchup(1, 3), new ArenaMatchup(4, 0) }, 2, 5, rules, db, Decks.Value, maxSteps: 400);
            var alone = MctsArena.PlayMatchups(h, u, new[] { new ArenaMatchup(1, 3) }, 2, 5, rules, db, Decks.Value, maxSteps: 400);
            Check.Seq(first.Games.Where(g => g.Matchup == 0), alone.Games);
        });

        yield return ("Arena matchups: a deck index outside the list, no matchups, or no pairs is refused", () =>
        {
            var db = TestData.All; var rules = World.LoadRuleset();
            var (h, u) = (MctsArena.Heuristic(db), MctsArena.UniformRandom(db));
            Check.Throws<ArgumentException>(() => MctsArena.PlayMatchups(h, u, new[] { new ArenaMatchup(0, 6) }, 1, 1, rules, db, Decks.Value));
            Check.Throws<ArgumentException>(() => MctsArena.PlayMatchups(h, u, Array.Empty<ArenaMatchup>(), 1, 1, rules, db, Decks.Value));
            Check.Throws<ArgumentOutOfRangeException>(() => MctsArena.PlayMatchups(h, u, new[] { new ArenaMatchup(0, 1) }, 0, 1, rules, db, Decks.Value));
        });

        yield return ("Arena matchups: the legacy Play gives the results it gave before explicit matchups existed", () =>
        {
            // Pinned from the arena as it was on main before the pairing was extracted (heuristic vs uniform, 6 pairs, 400 steps, pocket-v2).
            var db = TestData.All; var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));
            var (h, u) = (MctsArena.Heuristic(db), MctsArena.UniformRandom(db));
            foreach (var (seed, w, l, d) in new[] { (3L, 7, 3, 2), (7L, 9, 1, 2) })
            {
                var r = MctsArena.Play(h, u, 6, seed, rules, db, Decks.Value, maxSteps: 400);
                Check.Eq((w, l, d), (r.Wins, r.Losses, r.Draws), $"seed {seed}");
            }
        });
    }
}
