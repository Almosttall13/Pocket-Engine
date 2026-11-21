using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Each shipped deck resolves to released cards, is legal under the Standard rules, and plays seeded games against every deck (itself included) under pocket-v2.
/// </summary>
public static class C1PreconDeckTests
{
    private static string DeckDir => Path.Combine(RepoRoot(), "data", "decks");
    private static CardDatabase Db() => TestData.Released;
    private static Ruleset V2() => Ruleset.LoadFromFile(Path.Combine(RepoRoot(), "data", "rulesets", "pocket-v2.json"));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Shipped decks resolve to released cards and are legal under the Standard rules", () =>
        {
            var db = Db(); var files = Directory.GetFiles(DeckDir, "*.json");
            Check.True(files.Length > 0, "the shipped deck library is present");
            foreach (var file in files)
            {
                var deck = DeckList.LoadFromFile(file);
                var setups = new[] { new PlayerSetup("p", deck.EnergyTypes, deck.Resolve(db)), new PlayerSetup("q", deck.EnergyTypes, deck.Resolve(db)) };
                var problems = SetupValidator.Validate(V2(), db, setups, DeckRules.Standard);
                Check.Eq(0, problems.Count, $"{Path.GetFileName(file)}: {string.Join("; ", problems.Select(p => p.Message))}");
            }
        });

        yield return ("Shipped decks play seeded games in every pairing and both seats without an engine error or illegal action", () =>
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
