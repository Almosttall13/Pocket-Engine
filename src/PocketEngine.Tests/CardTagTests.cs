using System.Text.Json;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Card tags (Set Coverage - Round 3, gap G1): a `tags` list on a Pokemon card, a closed vocabulary kept as data (data/vocabulary/tags.json), and the `tag` check that effects read
/// as a condition or a query filter. A tag has no rules of its own; these tests pin the field, the load checks, the check, the data-driven vocabulary and the cards in the repo.
/// </summary>
public static class CardTagTests
{
    private static string Mon(string name, string tags, string types = "\"water\"") =>
        $$"""{ "id": "{{name}}", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": [{{types}}], {{(tags == "" ? "" : $"\"tags\": {tags}, ")}}"retreatCost": 1, "attacks": [], "abilities": [] } }""";

    private static string Set(params string[] cards) => $$"""{ "setId": "t", "setVersion": 1, "cards": [ {{string.Join(", ", cards)}} ] }""";

    private static string Write(string json, string? dir = null, string name = "set.json")
    {
        var path = Path.Combine(dir ?? Path.GetTempPath(), dir == null ? Path.GetRandomFileName() + ".json" : name);
        File.WriteAllText(path, json);
        return path;
    }

    private static string? Reject(string json, TagVocabulary? vocabulary = null)
    {
        var path = Write(json);
        try { var db = new CardDatabase(); if (vocabulary != null) db.Registries.Tags = vocabulary; db.LoadSetFile(path); return null; }
        catch (Exception ex) { return ex.Message.Replace("\n", " | "); }
        finally { File.Delete(path); }
    }

    private static World Board(string tagged, string untagged = "")
    {
        // A probe trainer that damages 30 to the opponent's Active ONLY if it is tagged, and 20 to every tagged Pokemon of the opponent (a query filter).
        const string effects = """
            { "type": "Damage", "amount": 30, "target": "activeOpponent", "condition": [ { "subject": "activeOpponent", "check": "tag", "value": "ultra_beasts" } ] },
            { "type": "Damage", "amount": 20, "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent", "filters": [ { "check": "tag", "value": ["future", "ancient"] } ] }, "selection": { "cardinality": { "mode": "all" } } } }
            """;
        var probe = $$"""{ "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } }""";
        var path = Write(Set(probe, Mon("Beast", "[\"ultra_beasts\"]"), Mon("Relic", "[\"ancient\"]"), Mon("Plain", "")));
        try { return new World(db => db.LoadSetFile(path)); } finally { File.Delete(path); }
    }

    private static int Play(World w)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == "Probe").Key, "p1");
        w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PocketEngine.Actions.PlayTrainerAction("p1", c.InstanceId));
        return 0;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Tags: a Pokemon card can carry tags from the vocabulary, and an untagged card has no `tags` member (so its content hash is unchanged)", () =>
        {
            var path = Write(Set(Mon("Beast", "[\"ultra_beasts\", \"dual_type\"]"), Mon("Plain", "")));
            try
            {
                var db = new CardDatabase().LoadSetFile(path);
                Check.Seq(new[] { "ultra_beasts", "dual_type" }, db.All().First(c => c.Name == "Beast").Pokemon!.Tags!);
                Check.True(db.All().First(c => c.Name == "Plain").Pokemon!.Tags == null, "an untagged card has no tags");
                Check.True(!JsonSerializer.Serialize(db.All().First(c => c.Name == "Plain").Pokemon).Contains("tags"), "an untagged card's content (the card database hash) does not mention tags");
            }
            finally { File.Delete(path); }
        });

        yield return ("Tags: an unknown tag is refused at load and the message lists the allowed ones; an empty or repeated list is refused too", () =>
        {
            var unknown = Reject(Set(Mon("Beast", "[\"ultra_beast\"]")));
            Check.True(unknown != null && unknown.Contains("unknown tag 'ultra_beast'") && unknown.Contains("ultra_beasts") && unknown.Contains("data/vocabulary/tags.json"), "unknown tag: " + unknown);
            Check.True(Reject(Set(Mon("Beast", "[]")))?.Contains("`tags` is empty") == true, "an empty list is refused");
            Check.True(Reject(Set(Mon("Beast", "[\"future\", \"future\"]")))?.Contains("listed twice") == true, "a repeated tag is refused");
        });

        yield return ("Tags: a Trainer played as a Pokemon (a Fossil) may carry tags too, and the same load check applies", () =>
        {
            string Fossil(string tags) => $$"""{ "id": "Fossil", "name": "Fossil", "cardType": "trainer", "trainer": { "kind": "item", "effects": [], "text": {}, "playAsPokemon": { "stage": "basic", "hp": 40, "types": ["colorless"], "tags": {{tags}}, "retreatCost": 9, "canRetreat": false, "attacks": [], "abilities": [] } } }""";
            Check.True(Reject(Set(Fossil("[\"ancient\"]"))) == null, "a known tag on a Fossil loads: " + Reject(Set(Fossil("[\"ancient\"]"))));
            var bad = Reject(Set(Fossil("[\"jurassic\"]"))); Check.True(bad?.Contains("unknown tag 'jurassic'") == true, "an unknown tag on a Fossil is refused: " + bad);
        });

        yield return ("Fossil: a Trainer played as a Pokemon is validated like a Pokemon at load (kind, HP, blank strings, the effects of its attacks and abilities)", () =>
        {
            string Fossil(string kind = "item", int hp = 40, string attacks = "", string weakness = "null") =>
                $$"""{ "id": "Fossil", "name": "Fossil", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [], "text": {}, "playAsPokemon": { "stage": "basic", "hp": {{hp}}, "types": ["colorless"], "weakness": {{weakness}}, "retreatCost": 9, "canRetreat": false, "attacks": [ {{attacks}} ], "abilities": [] } } }""";
            Check.True(Reject(Set(Fossil())) == null, "an ordinary Fossil loads: " + Reject(Set(Fossil())));
            Check.True(Reject(Set(Fossil(hp: 0)))?.Contains("positive `hp`") == true, "hp 0: " + Reject(Set(Fossil(hp: 0))));
            Check.True(Reject(Set(Fossil(weakness: "\"\"")))?.Contains("`weakness` is an empty string") == true, "a blank weakness");
            Check.True(Reject(Set(Fossil(kind: "supporter")))?.Contains("only an item can be played as a Pokemon") == true, "a Supporter cannot be a Fossil");
            var attack = """{ "id": "x", "name": { "en": "X" }, "cost": [], "damage": 10, "effects": [ { "type": "Damage", "amount": 10, "target": "nobody" } ], "text": {} }""";
            Check.True(Reject(Set(Fossil(attacks: attack))) != null, "an attack with an unknown target on a Fossil is refused at load, not mid-game");
        });

        yield return ("Tags: the `tag` check reads a condition's subject, and as a query filter a list means any of them", () =>
        {
            var w = Board("");
            var me = w.Put("p1", "Plain", "active");
            var foe = w.Put("p2", "Beast", "active"); var relic = w.Put("p2", "Relic", "bench"); var plain = w.Put("p2", "Plain", "bench");
            Play(w);
            Check.Eq(30 + 0, foe.Damage); // the Active is an Ultra Beast: the condition holds (30); it carries neither future nor ancient, so the filter does not touch it
            Check.Eq(20, relic.Damage);   // the filter reaches the tagged Pokemon on the Bench
            Check.Eq(0, plain.Damage);    // an untagged Pokemon is neither
            Check.Eq(0, me.Damage);
        });

        yield return ("Tags: a condition on an untagged Active does nothing", () =>
        {
            var w = Board("");
            w.Put("p1", "Plain", "active"); var foe = w.Put("p2", "Plain", "active");
            Play(w);
            Check.Eq(0, foe.Damage);
        });

        yield return ("Tags: a misspelt tag in a condition or a filter is refused at load, with the allowed names", () =>
        {
            string Probe(string effect) => Set($$"""{ "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effect}} ], "text": {} } }""");
            var cond = Reject(Probe("""{ "type": "Damage", "amount": 30, "target": "activeOpponent", "condition": [ { "subject": "activeOpponent", "check": "tag", "value": "ultrabeast" } ] }"""));
            Check.True(cond != null && cond.Contains("unknown tag 'ultrabeast'") && cond.Contains("ancient"), "condition: " + cond);
            var none = Reject(Probe("""{ "type": "Damage", "amount": 30, "target": "activeOpponent", "condition": [ { "subject": "activeOpponent", "check": "tag" } ] }"""));
            Check.True(none != null, "a tag check with no value is refused");
        });

        yield return ("Tags: the legacy `filter` of AttachEnergy / MoveEnergy / EnergyMultiplier accepts `tag` (it is a Pokemon check) and still refuses a misspelt key or tag", () =>
        {
            string Probe(string filter) => Set($$"""{ "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "AttachEnergy", "target": "chooseOwn", "energyType": "grass", "amount": 1, "source": "energyZone", "filter": {{filter}} } ], "text": {} } }""");
            Check.True(Reject(Probe("""{ "tag": "ancient" }""")) == null, "tag key: " + Reject(Probe("""{ "tag": "ancient" }""")));
            Check.True(Reject(Probe("""{ "tags": "ancient" }""")) != null, "a misspelt key is still refused (U14)");
            Check.True(Reject(Probe("""{ "tag": "ancients" }""")) != null, "a misspelt tag is refused");
        });

        yield return ("Tags: the vocabulary is data: a tag added to data/vocabulary/tags.json next to the cards is usable with no code change, and refused without it", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "tags-" + Path.GetRandomFileName());
            Directory.CreateDirectory(Path.Combine(root, "cards")); Directory.CreateDirectory(Path.Combine(root, "vocabulary"));
            try
            {
                File.WriteAllText(Path.Combine(root, "vocabulary", "tags.json"), """{ "tags": [ { "name": "ancient", "text": "" }, { "name": "prototype_tag", "text": "a tag for a prototype card" } ] }""");
                var cardFile = Write(Set(Mon("Proto", "[\"prototype_tag\"]")), Path.Combine(root, "cards"), "proto.json");
                var db = CardDatabase.FromDirectory(Path.Combine(root, "cards"));
                Check.Seq(new[] { "prototype_tag" }, db.All().First().Pokemon!.Tags!);
                Check.True(Reject(File.ReadAllText(cardFile))?.Contains("unknown tag 'prototype_tag'") == true, "the embedded default does not know it, so a card loaded on its own is refused");
                Check.True(Reject(File.ReadAllText(cardFile), TagVocabulary.FromFile(Path.Combine(root, "vocabulary", "tags.json"))) == null, "the same card loads with the file's vocabulary");
            }
            finally { Directory.Delete(root, true); }
        });

        yield return ("Tags: a vocabulary file with a repeated, upper-case or blank name is refused", () =>
        {
            foreach (var (json, expected) in new[]
            {
                ("""{ "tags": [ { "name": "a" }, { "name": "a" } ] }""", "listed twice"),
                ("""{ "tags": [ { "name": "Ancient" } ] }""", "lower case"),
                ("""{ "tags": [ { "name": " " } ] }""", "no `name`"),
                ("""{ "list": [] }""", "expected"),
            })
            {
                var path = Write(json);
                try { try { TagVocabulary.FromFile(path); Check.True(false, $"{json} should be refused"); } catch (InvalidDataException ex) { Check.True(ex.Message.Contains(expected), $"{json}: {ex.Message}"); } }
                finally { File.Delete(path); }
            }
        });

        yield return ("Tags: the build embeds data/vocabulary/tags.json, and the default is that file", () =>
        {
            var file = TagVocabulary.FromFile(Path.Combine(World.RepoRoot(), "data", "vocabulary", "tags.json"));
            Check.Seq(file.Names.ToList(), TagVocabulary.Default.Names.ToList());
            foreach (var name in new[] { "ancient", "future", "ultra_beasts", "dual_type" }) Check.True(TagVocabulary.Default.IsKnown(name), name);
        });

        yield return ("Tags: schemas/card.schema.json lists the vocabulary's names for `tags`", () =>
        {
            var schema = File.ReadAllText(CardSchema.Path);
            using var doc = JsonDocument.Parse(schema);
            var items = doc.RootElement.GetProperty("$defs").GetProperty("pokemon").GetProperty("properties").GetProperty("tags").GetProperty("items").GetProperty("enum");
            Check.Seq(TagVocabulary.Default.Names.ToList(), items.EnumerateArray().Select(e => e.GetString()!).ToList());
        });

        yield return ("Tags: every card in data/cards carries exactly the tags the public dataset gives it (data/reference/cards.json `special_tags`)", () =>
        {
            var root = World.RepoRoot();
            var db = CardDatabase.FromDirectory(Path.Combine(root, "data", "cards"), CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress);
            using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "data", "reference", "cards.json")));
            var cards = reference.RootElement.GetProperty("cards");
            var wrong = new List<string>(); int checkedCount = 0, tagged = 0;
            foreach (var card in db.All().Where(c => c.InPlayPokemon != null))
            {
                if (!cards.TryGetProperty(card.Id.ToLowerInvariant(), out var entry)) continue;
                var expected = entry.TryGetProperty("special_tags", out var t) ? t.EnumerateArray().Select(e => e.GetString()!).OrderBy(x => x, StringComparer.Ordinal).ToList() : new List<string>();
                var actual = (card.InPlayPokemon!.Tags ?? new List<string>()).OrderBy(x => x, StringComparer.Ordinal).ToList();
                checkedCount++; if (expected.Count > 0) tagged++;
                if (!expected.SequenceEqual(actual)) wrong.Add($"{card.Id} {card.Name}: card file [{string.Join(", ", actual)}], dataset [{string.Join(", ", expected)}]");
            }
            Check.True(checkedCount > 400, $"the check read the reference ({checkedCount} cards)");
            Check.True(tagged >= 4, $"the tagged cards the repo holds were found ({tagged})");
            Check.True(wrong.Count == 0, "cards whose tags differ from the dataset:\n  " + string.Join("\n  ", wrong));
        });
    }
}
