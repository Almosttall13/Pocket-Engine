using System.Text.Json;
using System.Text.RegularExpressions;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// The worked examples of docs/cards/authoring-start.md (Milestone 6 G5), read from the page itself: every JSON block is loaded as a card, and every card is
/// played and does what its printed text says. An example without a test here fails, so the page cannot show a card that does not work.
/// </summary>
public static class AuthoringStartTests
{
    private const string Page = "docs/cards/authoring-start.md";
    private const string Set = "guide";

    private static IReadOnlyList<string> Examples() =>
        [.. Regex.Matches(File.ReadAllText(Path.Combine(World.RepoRoot(), Page)).ReplaceLineEndings("\n"), "^```json\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline).Select(m => m.Groups[1].Value)];

    /// <summary>A table with every example card in its card database, loaded the way a card file is.</summary>
    private static World Table() => new(db => Load(db, string.Join(",", Examples())));

    private static void Load(CardDatabase db, string cards)
    {
        string path = Path.Combine(Path.GetTempPath(), "authoring-start-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ \"setId\": \"" + Set + "\", \"setVersion\": 1, \"cards\": [" + cards + "] }");
        try { db.LoadSetFile(path); db.ValidateEvolutionLinks(); } finally { File.Delete(path); }
    }

    private static CardInstance Put(World w, string player, string name, string zone, params string[] energy)
    {
        var card = new CardInstance(w.Db.All().Single(c => c.SetId == Set && c.Name == name).Key, player);
        card.AttachedEnergy.AddRange(energy);
        var side = w.S.Player(player);
        switch (zone) { case "active": side.Active = card; break; case "bench": side.Bench.Add(card); break; case "hand": side.Hand.Add(card); break; case "deck": side.Deck.Add(card); break; default: throw new ArgumentException(zone); }
        w.Engine.RebaselineInvariants();
        return card;
    }

    private static void Play(World w, string trainer) => w.Engine.Act(new PlayTrainerAction("p1", Put(w, "p1", trainer, "hand").InstanceId));
    private static void Pick(World w, CardInstance card) => w.Engine.Act(new SubmitChoiceAction(w.S.PendingChoice!.PlayerId, ChoiceResponse.ForInstance(w.S.PendingChoice.ContextId, card.InstanceId)));

    /// <summary>The example as your Active, with Energy, against a 200 HP Pokémon without Weakness; returns what its attack dealt.</summary>
    private static (World W, CardInstance You, CardInstance Them) Duel(string name, params string[] energy)
    {
        var w = Table();
        return (w, Put(w, "p1", name, "active", energy), w.Put("p2", "Big", "active"));
    }
    private static int Hit(World w, string attack, CardInstance target) => w.Engine.Act(new AttackAction("p1", attack)).Dealt(target);

    private static readonly (string Card, Action Play)[] Played =
    [
        ("Leaf Pup", () => { var (w, _, them) = Duel("Leaf Pup", "grass", "fire"); Check.Eq(40, Hit(w, "nibble", them)); }),
        ("Grudge Cub", () =>
        {
            foreach (var (before, dealt) in new[] { (0, 30), (10, 70) })
            { var (w, _, them) = Duel("Grudge Cub", "fire"); them.Damage = before; Check.Eq(dealt, Hit(w, "press-on", them), $"{before} damage before"); }
        }),
        ("Coin Crab", () =>
        {
            foreach (int heads in new[] { 0, 1, 2 })
            {
                var (w, _, them) = Duel("Coin Crab", "water");
                for (int coin = 0; coin < 2; coin++) w.Rng.Coins.Enqueue(coin < heads);
                Check.Eq(20 + 30 * heads, Hit(w, "double-pinch", them), heads + " heads");
            }
        }),
        ("Static Mole", () =>
        {
            foreach (bool heads in new[] { true, false })
            {
                var (w, _, them) = Duel("Static Mole", "lightning"); w.Rng.Coins.Enqueue(heads);
                bool paralyzed = w.Engine.Act(new AttackAction("p1", "jolt")).Events.Any(e => e.Type == "StatusApplied");
                Check.Eq(heads, paralyzed); Check.Eq(20, them.Damage);
            }
        }),
        ("Dart Finch", () =>
        {
            var (w, _, them) = Duel("Dart Finch", "fire", "water"); var benched = w.Put("p2", "Water", "bench");
            w.Engine.Act(new AttackAction("p1", "long-dart"));
            Pick(w, benched);
            Check.Eq(30, benched.Damage); Check.Eq(0, them.Damage);
        }),
        ("Ember Kit", () =>
        {
            var (w, you, them) = Duel("Ember Kit", "fire", "water");
            Check.Eq(50, Hit(w, "flare", them)); Check.Seq(["water"], you.AttachedEnergy);
        }),
        ("Leaf Hound", () =>
        {
            var (w, pup, _) = Duel("Leaf Pup"); var hound = Put(w, "p1", "Leaf Hound", "hand");
            w.Engine.Act(new EvolvePokemonAction("p1", pup.InstanceId, hound.InstanceId));
            var active = w.P1.Active!;
            Check.Eq(hound.DefinitionKey, active.DefinitionKey, "evolved");
            var use = new UseAbilityAction("p1", active.InstanceId, "sunbathe");
            w.Engine.Act(use);
            Check.Seq(["grass"], active.AttachedEnergy);
            Check.False(w.Engine.WouldAdmit(use, out _), "once a turn");
        }),
        ("Shell Snail", () =>
        {
            var w = Table(); Put(w, "p1", "Leaf Pup", "active", "grass", "grass"); var snail = Put(w, "p2", "Shell Snail", "active");
            Check.Eq(30, Hit(w, "nibble", snail));
        }),
        ("Herbal Wrap", () =>
        {
            var (w, you, _) = Duel("Leaf Pup"); var benched = w.Put("p1", "Water", "bench");
            you.Damage = 40; you.StatusConditions.Add(StatusCondition.Poisoned); benched.Damage = 40;
            Play(w, "Herbal Wrap"); Pick(w, you);
            Check.Eq(10, you.Damage); Check.Eq(0, you.StatusConditions.Count, "the same Pokémon recovers"); Check.Eq(40, benched.Damage);
            Check.True(w.S.PendingChoice == null, "asked once");
        }),
        ("Pet Shop Owner", () =>
        {
            var (w, _, _) = Duel("Leaf Pup"); w.P1.Deck.Clear(); Put(w, "p1", "Leaf Hound", "deck"); Put(w, "p1", "Coin Crab", "deck");
            Play(w, "Pet Shop Owner");
            Check.Seq(["Coin Crab"], w.P1.Hand.Select(c => w.Db.Get(c.DefinitionKey).Name)); Check.Eq(1, w.P1.Deck.Count);
        }),
        ("Pep Talk", () => { var (w, _, them) = Duel("Leaf Pup", "grass", "grass"); Play(w, "Pep Talk"); Check.Eq(60, Hit(w, "nibble", them)); }),
        ("Bramble Vest", () =>
        {
            var w = Table(); var you = Put(w, "p1", "Leaf Pup", "active", "grass", "grass"); var them = Put(w, "p2", "Shell Snail", "active");
            var tool = Put(w, "p2", "Bramble Vest", "hand"); w.P2.Hand.Remove(tool); them.AttachTool(tool.DefinitionKey, tool.InstanceId);
            w.Engine.Act(new AttackAction("p1", "nibble"));
            Check.Eq(20, you.Damage);
        }),
        ("Hill Track", () =>
        {
            foreach (var (attacker, attack, dealt) in new[] { ("Leaf Hound", "bite", 70), ("Leaf Pup", "nibble", 40) })
            { var (w, _, them) = Duel(attacker, "grass", "grass"); Play(w, "Hill Track"); Check.Eq(dealt, Hit(w, attack, them), attacker); }
        }),
    ];

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Authoring start guide: every example on the page is a card with a test that plays it, and the page has every card tested", () =>
        {
            var names = Examples().Select(e => { using var card = JsonDocument.Parse(e); return card.RootElement.GetProperty("name").GetString()!; });
            Check.Seq(Played.Select(p => p.Card), names);
        });
        yield return ("Authoring guide: the worked example of section 9 loads and attaches the Energy only on heads", () =>
        {
            string guide = File.ReadAllText(Path.Combine(World.RepoRoot(), "docs/cards/authoring-cards-and-effects.md")).ReplaceLineEndings("\n");
            string attack = Regex.Match(guide, "^## 9\\..*?^```json\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value;
            foreach (bool heads in new[] { true, false })
            {
                var w = new World(db => Load(db, """{ "id": "X-1", "name": "Sharer", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1, "attacks": [""" + attack + "] } }"));
                Put(w, "p1", "Sharer", "active", "fire"); var benched = w.Put("p1", "Fire", "bench"); var them = w.Put("p2", "Big", "active");
                w.Rng.Coins.Enqueue(heads);
                Check.Eq(30, Hit(w, "attack-ember-share", them)); Check.Seq(heads ? ["fire"] : Array.Empty<string>(), benched.AttachedEnergy);
            }
        });
        foreach (var (card, play) in Played) yield return ("Authoring start guide: " + card + " loads from the page and does what its text says", play);
    }
}
