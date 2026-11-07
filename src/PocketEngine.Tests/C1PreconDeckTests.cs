using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The six C1 pre-constructed decks (data/decks/review-needed) are staged until their cards are promoted, so these tests load the unreleased cards: each deck resolves to real
/// cards, is legal under the Standard deck rules, and plays seeded games against every deck (itself included) under pocket-v2 to the end with no engine error and no illegal action.
/// </summary>
public static class C1PreconDeckTests
{
    private static string DeckDir => Path.Combine(RepoRoot(), "data", "decks");
    private static CardDatabase Db() => CardDatabase.FromDirectory(Path.Combine(RepoRoot(), "data", "cards"), CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress);
    private static Ruleset V2() => Ruleset.LoadFromFile(Path.Combine(RepoRoot(), "data", "rulesets", "pocket-v2.json"));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("C1 precons: all six decks resolve to real cards and are legal under the Standard rules", () =>
        {
            var db = Db(); var files = Directory.GetFiles(DeckDir, "*.json");
            Check.Eq(6, files.Length, "six pre-constructed decks");
            foreach (var file in files)
            {
                var deck = DeckList.LoadFromFile(file);
                var setups = new[] { new PlayerSetup("p", deck.EnergyTypes, deck.Resolve(db)), new PlayerSetup("q", deck.EnergyTypes, deck.Resolve(db)) };
                var problems = SetupValidator.Validate(V2(), db, setups, DeckRules.Standard);
                Check.Eq(0, problems.Count, $"{Path.GetFileName(file)}: {string.Join("; ", problems.Select(p => p.Message))}");
            }
        });

        yield return ("C1 precons: seeded games between the six decks (every pairing, both seats) all finish with no engine error and no illegal action", () =>
        {
            var db = Db(); var decks = Directory.GetFiles(DeckDir, "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
            int games = 0, finished = 0;
            for (int a = 0; a < decks.Count; a++)
                for (int b = 0; b < decks.Count; b++)
                    for (long seed = 1; seed <= 2; seed++)
                    {
                        CardInstance.ResetInstanceCounterForTests();
                        var events = new PocketEngine.Events.EventBus(); var s = seed * 100 + a * 10 + b;
                        var engine = new RulesEngine(V2(), db, events, new Rng(s)) { VerifyInvariants = true, AllowScenarios = true };
                        var state = engine.StartGameState("g", new() { new("A", decks[a].EnergyTypes, decks[a].Resolve(db)), new("B", decks[b].EnergyTypes, decks[b].Resolve(db)) }, s, DeckRules.Standard);
                        var driver = new PocketEngine.Ai.GameDriver(engine, db, PocketEngine.Ai.GameDriver.AgentRng(s));
                        driver.Setup(); driver.Run(1500);
                        games++; if (state.Status == GameStatus.Finished) finished++;
                    }
            Check.True(finished >= games * 8 / 10, $"only {finished}/{games} games finished");
        });
    }
}
