using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// C2 (Legend of the Silver Ocean) TEASER probes, from the trailer cards (2026-12). The wording below is the PUBLISHED trailer text as reported by the press; energy costs, weaknesses and retreat costs were not
/// all shown, so every cost here is a placeholder and these probes say only whether the MECHANIC loads. Same method as <see cref="C2RumorProbeTests"/>: the most natural encoding through the real loader,
/// expectation written first. `RefusedWith` null = loads. Before the first run the prediction was: everything loads except T09 (Rotom: "for each Item card in your discard pile" - the `per` filter on
/// `discardSize` did not exist; the same missing piece as rumor R13). T09 was built in the same sitting, so its row now expects "loads"; the failing first run is recorded in docs/cards/coverage/c2-teaser-cards.md.
/// </summary>
public static class C2TeaserProbeTests
{
    private sealed record Probe(string Id, string Card, string CardJson, string? RefusedWith);

    private static string Mon(string attacks = "", string abilities = "", string types = "\"colorless\"", string name = "TeaserProbe") =>
        $$"""{ "id": "X-1", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": [{{types}}], "retreatCost": 1, "attacks": [ {{attacks}} ], "abilities": [ {{abilities}} ] } }""";

    private static string Atk(string effects, string damage = "30") =>
        $$"""{ "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": {{damage}}, "effects": [ {{effects}} ], "text": {} }""";

    private static string Trainer(string kind, string effects) =>
        $$"""{ "id": "X-1", "name": "TeaserProbe", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effects}} ], "text": {} } }""";

    private static readonly Probe[] Probes =
    {
        new("T01", "Lugia ex / Sea Guardian's Storm: discard all Energy from this Pokemon",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "any", "amount": "all" }""", "200")), null),
        new("T02", "Mega Delphox ex / Mystic Flare: Burned and Confused",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeOpponent", "status": "burned" }, { "type": "ApplyStatus", "target": "activeOpponent", "status": "confused" }""", "110"), types: "\"fire\", \"psychic\""), null),
        new("T03", "Mega Starmie ex / Galaxy Knuckle: 20 damage to itself",
            Mon(attacks: Atk("""{ "type": "Damage", "amount": 20, "target": "self" }""", "150")), null),
        new("T04", "Piplup ex / Bratty Bubble: attach a Water Energy from the Energy Zone to 1 of your Benched Pokemon",
            Mon(attacks: Atk("""{ "type": "AttachEnergy", "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }, "energyType": "water", "amount": 1, "source": "energyZone" }""", "40")), null),
        new("T05", "Bellossom / Petal Blizzard: 40 damage to each of your opponent's Pokemon",
            Mon(attacks: Atk("""{ "type": "Damage", "amount": 40, "target": "allOpponent" }""", "0")), null),
        new("T06", "Dragapult / Dragon Darts: 60 damage to 2 of your opponent's Pokemon",
            Mon(attacks: Atk("""{ "type": "Damage", "amount": 60, "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 2 }, "selectionMode": "choose", "chooser": "controller" } } }""", "0")), null),
        new("T07", "Alolan Raichu / Zip-Zap Surfing: Paralyzed if this Pokemon moved from the Bench to the Active Spot this turn",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeOpponent", "status": "paralyzed", "condition": [ { "subject": "self", "check": "movedToActiveThisTurn" } ] }""", "80")), null),
        new("T08", "Kingdra / Aqua Burst: 30 damage for each Water Energy attached to this Pokemon",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": { "subject": "activeSelf", "count": "energyAttached", "filter": { "type": "water" } } }""", "0")), null),
        new("T09", "Rotom / Junk Spark: 10 more damage for each Item card in your discard pile",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 10, "per": { "subject": "player", "count": "discardSize", "filter": { "cardType": "item" } } }""", "10")), null),
        new("T10", "Relicanth / Dive: flip a coin; heads prevents all damage and effects (Dugtrio's own encoding)",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "DamagePrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" }, { "type": "EffectPrevention", "direction": "incoming", "target": "self", "duration": "opponentNextTurn" } ] }""", "50")), null),
        new("T11", "Sinistea / Dual Draw: each player draws a card",
            Mon(attacks: Atk("""{ "type": "Draw", "amount": 1 }, { "type": "Draw", "amount": 1, "target": "allOpponent" }""", "0")), null),
        new("T12", "Silver Feather: attach 2 Water Energy from your discard pile to your Active Lugia ex",
            Trainer("item", """{ "type": "AttachEnergy", "target": "activeSelf", "filter": { "name": "Lugia ex" }, "energyType": "water", "amount": 2, "source": "discardPile" }"""), null),
        new("T13", "Sunken Temple: prevent all damage to Benched Pokemon from attacks and Abilities (both sides)",
            Trainer("stadium", """{ "type": "DamagePrevention", "direction": "incoming", "binding": "global", "duration": "permanent", "includesAbilityDamage": true, "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }"""), null),
        new("T14", "Young Expeditioner: your Basic Pokemon take -20 damage from attacks during the opponent's next turn",
            Trainer("supporter", """{ "type": "DamageModifier", "direction": "incoming", "binding": "team", "target": "allSelf", "amount": -20, "duration": "opponentNextTurn", "condition": [ { "subject": "self", "check": "stage", "value": "basic" } ] }"""), null),
        new("T15", "Mega Delphox ex / Mega Starmie ex shape: dual-type Mega ex, knockoutPoints 3",
            """{ "id": "X-1", "name": "Mega Probe ex", "cardType": "pokemon", "pokemon": { "stage": "stage2", "evolvesFrom": "Probe", "hp": 210, "types": ["fire", "psychic"], "tags": ["dual_type"], "retreatCost": 2, "attacks": [], "abilities": [], "knockoutPoints": 3 } }""", null),
    };

    private static string? TryLoad(string cardJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "teaser", "setVersion": 1, "cards": [ {{cardJson}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return null; }
        catch (Exception ex) { return ex.Message.Replace("\n", " "); }
        finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var probe in Probes)
            yield return ($"C2 teaser probe {probe.Id} ({probe.Card.Split(':')[0]}) {(probe.RefusedWith == null ? "loads" : "is refused (gap)")}", () =>
            {
                var error = TryLoad(probe.CardJson);
                Console.WriteLine($"#   {probe.Id}: {(error == null ? "loads" : "refused: " + (error.Length > 500 ? error[..500] : error))}");
                if (probe.RefusedWith == null) Check.True(error == null, $"TEASER '{probe.Card}' should load but the loader says: {error}");
                else Check.True(error != null, $"TEASER '{probe.Card}' was expected to be refused but it loads now: flip this expectation");
            });
    }
}
