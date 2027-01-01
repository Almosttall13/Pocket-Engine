using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>What the rule-based habits read from a card's effects (<see cref="EffectReader"/>): the estimate matches the card text, and reading it makes a better player.</summary>
public static class EffectReaderTests
{
    private static CardDefinition Card(string name, string attackId) => TestData.All.FindByName(name).First(c => c.InPlayPokemon?.Attacks.Any(a => a.Id == attackId) == true);

    private static CardView Mon(string id, string owner, CardDefinition card, int damage = 0, params EnergyType[] energy) => new(id, card.Key, owner, damage, energy, [], [], []);

    private static PlayerView Side(string id, CardView active, params CardView[] bench) => new(id, [], 0, active, bench, [], 0, 10, [], [], null, true, []);

    private static AttackEstimate Of(string name, string attackId, int damage = 0, EnergyType[]? energy = null, CardDefinition[]? bench = null)
    {
        var card = Card(name, attackId);
        var user = Mon("a", "me", card, damage, energy ?? []);
        var foe = Mon("z", "you", Card("Magnemite", "tackle"));
        var view = new GameView("g", "me", GameStatus.InProgress, null, 5, "me", null, null, ["me", "you"], null, new Dictionary<string, PlayerView>
        {
            ["me"] = Side("me", user, (bench ?? []).Select((b, i) => Mon("b" + i, "me", b)).ToArray()),
            ["you"] = Side("you", foe),
        }, null);
        return EffectReader.For(TestData.All).Estimate(new EffectReader.Table(view, user, foe), card.InPlayPokemon!.Attacks.First(a => a.Id == attackId));
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Effects: an attack is worth what its text does on this table, coins as their average", () =>
        {
            var (magnemite, mankey) = (Card("Magnemite", "lightning-ball"), Card("Primeape", "punch"));
            Check.Eq(20.0, Of("Magnemite", "lightning-ball").Damage, "a plain attack");
            Check.Eq(0.0, Of("Pikachu ex", "circle-circuit").Damage, "nobody on the Bench");
            Check.Eq(60.0, Of("Pikachu ex", "circle-circuit", bench: [magnemite, mankey, magnemite]).Damage, "30 for each Benched [L]");
            Check.Eq(100.0, Of("Zapdos ex", "thundering-hurricane").Damage, "4 coins, 50 for each heads");
            Check.Eq(45.0, Of("Brute Bonnet", "spirited-smack").Damage, "nothing on tails");
            Check.Eq(40.0, Of("Primeape", "fight-back").Damage, "unhurt");
            Check.Eq(100.0, Of("Primeape", "fight-back", damage: 10).Damage, "60 more when hurt");
            Check.Eq(70.0, Of("Primeape", "rage", damage: 40).Damage, "as much more as the damage on it");
            Check.True(Of("Magnemite", "thunder-shock").Side > 0, "half a chance to Paralyze is worth something");
            Check.True(Of("Pikachu ex", "thundertail", energy: [EnergyType.Lightning, EnergyType.Lightning]).Side < 0, "Energy lost counts against it");
        });

        yield return ("Effects: the player who reads them beats the one who reads printed numbers, over 400 games with every shipped deck", () =>
        {
            var db = TestData.All; double score = 0; int games = 0;
            var ruleset = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json"));
            var decks = Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
            AgentFactory Player(bool reads) => (_, id, seed) => new TacticalAgent(id, db, GameDriver.AgentRng(seed + id[0]), reads);
            for (int pair = 0; pair < 200; pair++)
                foreach (bool first in new[] { true, false })
                {
                    var o = MctsArena.PlayGame(Player(first), Player(!first), 1900 + pair, decks[pair % decks.Count], decks[(pair * 7 + 3) % decks.Count], ruleset, db, 1500);
                    score += o.WinnerSeat == null ? .5 : o.WinnerSeat == (first ? "A" : "B") ? 1 : 0; games++;
                }
            Check.True(score / games > .51, $"{score} of {games}");
        });
    }
}
