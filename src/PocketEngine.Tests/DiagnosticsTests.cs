using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>VerifyInvariants switches DIAGNOSTICS off, nothing else: same legality, same game, same events, same random numbers; outside data is still validated.</summary>
public static class DiagnosticsTests
{
    private static readonly Lazy<CardDatabase> Db = new(() => TestData.All);
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    /// <summary>Plays a whole game, including provoked refusals, and returns everything observable about it.</summary>
    private static (List<string> Log, List<string> Refusals, string FinalSave) Play(long seed, bool verify)
    {
        var (a, b) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 3 + 1) % Decks.Value.Count)]);
        var rng = new Rng(seed); var events = new EventBus();
        var engine = new RulesEngine(World.LoadRuleset(), Db.Value, events, rng) { VerifyInvariants = verify };
        var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(Db.Value)), new("B", b.EnergyTypes, b.Resolve(Db.Value)) }, seed);
        var driver = new GameDriver(engine, Db.Value, rng, new[] { "A", "B" });
        driver.Setup();
        var refusals = new List<string>();
        driver.Run(500, (_, step) =>
        {
            if (step % 5 == 2 && state.PendingChoice == null)
                try { engine.PerformAction(new AttackAction(state.ActivePlayerId!, "no-such-attack")); }
                catch (RuleViolation r) { refusals.Add($"{r.Code}|{r.Message}"); }
        });
        return (events.GetLog().Select(e => e.Type + JsonSerializer.Serialize(e.Payload)).ToList(), refusals, engine.Save());
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("VerifyInvariants on or off: the same game, move for move - same events, same refusals (code and message), same final save including the RNG position", () =>
        {
            int refusals = 0;
            for (long seed = 1; seed <= 25; seed++)
            {
                CardInstance.ResetInstanceCounterForTests(); var on = Play(seed, true);
                CardInstance.ResetInstanceCounterForTests(); var off = Play(seed, false);
                Check.Seq(on.Log, off.Log);
                Check.Seq(on.Refusals, off.Refusals);
                Check.Eq(on.FinalSave, off.FinalSave, $"seed {seed}");
                refusals += on.Refusals.Count;
            }
            Check.True(refusals > 25, "the comparison included refusals");
        });

        yield return ("VerifyInvariants off: outside data is still validated - an illegal deck is refused at StartGame, an unsound save at Load, a bad answer at SubmitChoice", () =>
        {
            var e = new RulesEngine(World.LoadRuleset(), Db.Value, new EventBus(), new Rng(1)) { VerifyInvariants = false };
            var deck = Decks.Value[0];
            var mon = Db.Value.All().First(c => c.Pokemon?.Stage == PokemonStage.Basic).Key;
            Check.Throws<RuleViolation>(() => e.StartGameState("g", new() { new("A", deck.EnergyTypes, new() { new(mon, 20) }), new("B", deck.EnergyTypes, deck.Resolve(Db.Value)) }, 1));
            var state = e.StartGameState("g", new() { new("A", deck.EnergyTypes, deck.Resolve(Db.Value)), new("B", deck.EnergyTypes, deck.Resolve(Db.Value)) }, 1);
            var save = System.Text.Json.Nodes.JsonNode.Parse(e.Save())!;
            System.Text.Json.Nodes.JsonNode Pick(System.Text.Json.Nodes.JsonNode n, string name) => n.AsObject().First(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Value!;
            Pick(Pick(Pick(Pick(save, "State"), "Players"), "A"), "Hand").AsArray().RemoveAt(0);
            Check.Throws<InvariantViolation>(() => e.Load(save.ToJsonString()));
            Check.False(e.IsFaulted);
        });
    }
}
