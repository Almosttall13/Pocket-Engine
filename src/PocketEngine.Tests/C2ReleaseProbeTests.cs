using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// Legend of the Silver Ocean (C2) and the Promo-C cards released with it (P-C-011, P-C-014 to P-C-027): the REAL card text (2026-12-16), probed the same way as
/// <see cref="C2RumorProbeTests"/>. Only texts with no encoded twin are probed here; a text whose wording (numbers, types and names aside) equals a card already in
/// data/cards is written like that card (docs/cards/coverage/c2-release-audit.md lists both). `RefusedWith` null: the loader should accept the most natural encoding;
/// "*": refused (an engine gap). The expectation was written BEFORE the first run. A probe says only that the encoding LOADS: each card still gets a play test when it is written.
/// </summary>
public static class C2ReleaseProbeTests
{
    private sealed record Probe(string Id, string Card, string Text, string CardJson, string? RefusedWith);

    private static string Mon(string attacks = "", string abilities = "", string types = "\"colorless\"", string name = "ReleaseProbe") =>
        $$"""{ "id": "X-1", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": [{{types}}], "retreatCost": 1, "attacks": [ {{attacks}} ], "abilities": [ {{abilities}} ] } }""";

    private static string Atk(string effects, string damage = "20") =>
        $$"""{ "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": {{damage}}, "effects": [ {{effects}} ], "text": {} }""";

    private static string Abi(string effects, string usage = "onceEachTurn") =>
        $$"""{ "id": "a", "name": { "en": "A" }, "usage": "{{usage}}", "effects": [ {{effects}} ], "text": {} }""";

    private static string Trainer(string kind, string effects) =>
        $$"""{ "id": "X-1", "name": "ReleaseProbe", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effects}} ], "text": {} } }""";

    private const string GiantBombDiscard = """{ "type": "Reaction", "on": "endOfTurn", "binding": "instance", "condition": [ { "subject": "event", "check": "eventTurn", "value": "opponent" } ], "then": [ { "type": "Discard", "target": { "query": { "entity": "tool", "zone": { "location": "attached" }, "owner": "self", "filters": [ { "check": "isSource" } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } } } ] }""";

    private static readonly Probe[] Probes =
    {
        // ---------- texts that read like a rumor template (C2RumorProbeTests), now with the real values ----------
        new("V01", "C2-005 Venomoth / P-C-014 Venomoth, Stinging Scales", "Once during your turn ... Do 10 damage to EACH of your opponent's Pokemon that has damage on it. (R01, 'each' reading)",
            Mon(abilities: Abi("""{ "type": "Damage", "amount": 10, "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent", "filters": [ { "check": "damage", "operator": ">", "value": 0 } ] }, "selection": { "cardinality": { "mode": "all" } } } }""")), null),
        new("V02", "C2-078 Pidgeot, Mach Draw", "Once during your turn, you may use this Ability. Draw a card. (R02)",
            Mon(abilities: Abi("""{ "type": "Draw", "amount": 1 }""")), null),
        new("V03", "C2-041 Togekiss, Cheering Tailwind", "As long as this Pokemon is in play, attacks used by your Basic Pokemon do +30 damage to your opponent's Active Pokemon. (R03 changed: the ATTACKER is Basic; written like Training Area, which also reads 'to the opponent's Active Pokemon' with no target)",
            Mon(abilities: Abi("""{ "type": "DamageModifier", "direction": "outgoing", "binding": "team", "amount": 30, "duration": "permanent", "condition": [ { "subject": "self", "check": "stage", "value": "basic" } ] }""", "passive")), null),
        new("V04", "C2-056 Claydol, Seal in Clay", "As long as this Pokemon is in play, each player can't attach any Pokemon Tools from their hand. (R04)",
            Mon(abilities: Abi("""{ "type": "Denial", "deny": "tool", "target": "self", "binding": "global" }, { "type": "Denial", "deny": "tool", "target": "allOpponent", "binding": "global" }""", "passive")), null),
        new("V05", "C2-083 Silver Feather", "Attach 2 Water Energy from your discard pile to your Active Lugia ex. (R05)",
            Trainer("item", """{ "type": "AttachEnergy", "target": "activeSelf", "filter": { "name": "Lugia ex" }, "energyType": "water", "amount": 2, "source": "discardPile" }"""), null),
        new("V06", "C2-085 Canari", "Put 2 random Basic Lightning Pokemon from your deck into your hand. (R06 plus a stage)",
            Trainer("supporter", """{ "type": "SearchRandom", "filter": { "cardType": "pokemon", "type": "lightning", "stage": "basic" }, "count": 2, "destination": "hand" }"""), null),
        new("V07", "C2-086 Grimsley", "Flip a coin. If heads, during this turn, attacks used by your Liepard or Bisharp do +100 damage to your opponent's Active Pokemon. (R07)",
            Trainer("supporter", """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": "activeOpponent", "amount": 100, "duration": "thisTurn", "appliesWhen": [ { "subject": "self", "check": "name", "value": ["Liepard", "Bisharp"] } ] } ] }"""), null),
        new("V08", "C2-087 Young Expeditioner", "During your opponent's next turn, all of your Basic Pokemon take -20 damage from attacks from your opponent's Pokemon. (R08)",
            Trainer("supporter", """{ "type": "DamageModifier", "direction": "incoming", "binding": "team", "target": { "type": "self" }, "amount": -20, "duration": "opponentNextTurn", "appliesWhen": [ { "subject": "self", "check": "stage", "value": "basic" } ] }"""), null),
        new("V09", "P-C-023 Alder", "During this turn, attacks used by your Bouffalant and Volcarona cost 2 less Colorless Energy. (R09)",
            Trainer("supporter", """{ "type": "CostModifier", "costType": "attack", "binding": "team", "target": "allSelf", "amount": -2, "energyType": "colorless", "duration": "thisTurn", "condition": [ { "subject": "self", "check": "name", "value": ["Bouffalant", "Volcarona"] } ] }"""), null),
        new("V10", "C2-084 Giant Bomb (discard half)", "If this card is attached to a Pokemon, discard it at the end of your opponent's turn. (R10b, as Metal Core Barrier writes it)",
            Trainer("tool", GiantBombDiscard), null),
        new("V11", "C2-084 Giant Bomb (threshold half)", "If the Pokemon this card is attached to is in the Active Spot and takes 120 or more damage from an attack of your opponent's Pokemon, do 80 damage to the Attacking Pokemon. (R11)",
            Trainer("tool", """{ "type": "Reaction", "on": "damaged", "condition": [ { "subject": "self", "check": "zone", "value": ["active"] }, { "subject": "event", "check": "eventDamage", "operator": ">=", "value": 120 } ], "then": [ { "type": "Damage", "amount": 80, "target": { "ref": "attacker", "of": "target" } } ] }"""), null), // G1 built 2026-12-16 (was refused)
        new("V12", "C2-019 Kingdra, Aqua Burst", "This attack does 30 damage for each Water Energy attached to this Pokemon. (R12)",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 30, "per": { "subject": "activeSelf", "count": "energyAttached", "filter": { "type": "water" } } }""", "0")), null),
        new("V13", "C2-049 Polteageist, Poltergeist", "Look at your opponent's hand, and this attack does 40 damage for each Trainer card you find there. (R13)",
            Mon(attacks: Atk("""{ "type": "RevealHand", "target": "allOpponent" }, { "type": "VariableDamage", "target": "activeOpponent", "amount": 40, "per": { "subject": "opponent", "count": "handSize", "filter": { "cardType": "trainer" } } }""", "0")), null), // G2 built 2026-12-16 (was refused)
        new("V14", "C2-075 Dragapult, Dragon Darts", "This attack does 60 damage to 2 of your opponent's Pokemon. (R14)",
            Mon(attacks: Atk("""{ "type": "Damage", "amount": 60, "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 2 }, "selectionMode": "choose", "chooser": "controller" } } }""", "0")), null),
        new("V15", "C2-030 Alolan Raichu, Zip-Zap Surfing", "During this turn, if this Pokemon moved from your Bench to the Active Spot, your opponent's Active Pokemon is now Paralyzed. (R15)",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeOpponent", "status": "paralyzed", "condition": [ { "subject": "self", "check": "movedToActiveThisTurn" } ] }""", "80")), null),
        new("V16", "C2-052 Machamp, Goal-Saving Chop", "During your opponent's next turn, they can't get any points. (R16)",
            Mon(attacks: Atk("""{ "type": "Reaction", "on": "knockedOut", "binding": "team", "duration": "opponentNextTurn", "then": [ { "type": "KnockoutPoints", "amount": "all" } ] }""", "100")), null),
        new("V17", "C2-072 Jirachi, Doom Desire", "Discard all Energy from this Pokemon. At the end of your opponent's next turn, Knock Out the Defending Pokemon. (R17: the Reaction lives on the Defending Pokemon, not on the spot)",
            Mon(attacks: Atk("""{ "type": "EnergyDiscard", "target": "self", "energyType": "all", "amount": "all" }, { "type": "Reaction", "on": "endOfTurn", "duration": "opponentNextTurn", "target": "activeOpponent", "then": [ { "type": "KnockOut", "target": { "ref": "holder" } } ] }""", "null")), null),
        new("V18", "C2-048 Sinistea, Dual Draw", "Each player draws a card. (R18)",
            Mon(attacks: Atk("""{ "type": "Draw", "amount": 1 }, { "type": "Draw", "amount": 1, "target": "allOpponent" }""", "null")), null),
        new("V19", "C2-088 Sunken Temple", "Prevent all damage done to Benched Pokemon (both yours and your opponent's) by the opponent's attacks and abilities. (R20)",
            Trainer("stadium", """{ "type": "DamageModifier", "direction": "incoming", "binding": "global", "amount": -9999, "duration": "permanent", "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }"""), null),
        new("V19b", "C2-088 Sunken Temple (as Protective Poncho writes it)", "... the same, as a Stadium DamagePrevention that also covers Ability damage (Protective Poncho, B2-147, is the Tool twin). (G3: DamagePrevention now takes `binding`, which a Stadium must set to global.) This is the encoding Sunken Temple uses.",
            Trainer("stadium", """{ "type": "DamagePrevention", "direction": "incoming", "binding": "global", "duration": "permanent", "includesAbilityDamage": true, "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }"""), null), // G3 built 2026-12-16 (was refused)

        // ---------- texts with no template and no encoded twin ----------
        new("V20", "C2-033 Rotom, Junk Spark (also B4-055 Rotom ex, reprinted as C2-129)", "This attack does 10 more damage for each Item card in your discard pile.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 10, "per": { "subject": "player", "count": "discardSize", "filter": { "cardType": "item" } } }""")), null), // G2 built 2026-12-16 (was refused)
        new("V21", "P-C-017 Mega Victreebel ex, Noxious Acid", "Your opponent's Active Pokemon is now Poisoned. Do 30 damage to this Pokemon instead of the usual amount for this Special Condition.",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeOpponent", "status": "poisoned", "poisonDamage": 30 }""", "80")), null), // G4 built 2026-12-16 as `poisonDamage` (an `amount` was refused)
        new("V22", "C2-014 Mega Delphox ex, Mystic Flare (dual type)", "A Fire/Psychic Pokemon. Your opponent's Active Pokemon is now Burned and Confused.",
            Mon(attacks: Atk("""{ "type": "ApplyStatus", "target": "activeOpponent", "status": "burned" }, { "type": "ApplyStatus", "target": "activeOpponent", "status": "confused" }""", "110"), types: "\"fire\", \"psychic\""), null),
        new("V23", "C2-013 Braixen, Alluring Fireball", "Switch in 1 of your opponent's Benched Pokemon to the Active Spot. If you do, this attack does 40 damage to the new Active Pokemon. ('if you do' read as: the opponent still has a Benched Pokemon after the swap, which is true exactly when a swap happened; a play test must confirm it)",
            Mon(attacks: Atk("""{ "type": "Switch", "target": { "query": { "entity": "pokemon", "zone": { "location": "active" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 } } }, "chooser": "controller", "destination": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller", "required": true } } }, { "type": "Damage", "amount": 40, "target": "activeOpponent", "condition": [ { "subject": "opponent", "check": "benchSize", "operator": ">=", "value": 1 } ] }""", "null")), null),
        new("V24", "C2-044 Sigilyph, Powerjack", "If your opponent's Active Pokemon has an Ability, this attack does 40 more damage.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 40, "condition": [ { "subject": "activeOpponent", "check": "hasAbility" } ] }""", "10")), null),
        new("V25", "C2-032 Lanturn, Aqua Spark", "If this Pokemon has any Water Energy attached, this attack does 60 more damage.",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 60, "condition": [ { "subject": "self", "check": "energyAttached", "energyType": "water", "operator": ">=", "value": 1 } ] }""", "60")), null),
        new("V26", "P-C-022 Lechonk, Follow the Scent", "Flip a coin. If heads, put a random card from your discard pile into your hand.",
            Mon(attacks: Atk("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "SearchRandom", "source": "discard", "count": 1, "destination": "hand" } ] }""", "null")), null),
        new("V27", "P-C-011 Alcremie, Sweets Overload", "This attack does 40 damage for each time your Pokemon used Sweets Relay during this game. (loads alone; the whole database must also hold an attack named Sweets Relay: A3B-036 Milcery, in review-needed)",
            Mon(attacks: Atk("""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 40, "per": { "subject": "player", "count": "attackUses:Sweets Relay" } }""", "0")), null),
    };

    private static string? TryLoad(string cardJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "c2probe", "setVersion": 1, "cards": [ {{cardJson}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return null; }
        catch (Exception ex) { return ex.Message.Replace("\n", " "); }
        finally { File.Delete(path); }
    }

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var probe in Probes)
            yield return ($"C2 release probe {probe.Id} ({probe.Card}) {(probe.RefusedWith == null ? "loads" : "is refused (gap)")}", () =>
            {
                var error = TryLoad(probe.CardJson);
                Console.WriteLine($"#   {probe.Id} {probe.Card}: {(error == null ? "loads" : "refused: " + (error.Length > 500 ? error[..500] : error))}");
                if (probe.RefusedWith == null) Check.True(error == null, $"C2 '{probe.Text}' should load but the loader says: {error}");
                else Check.True(error != null, $"C2 '{probe.Text}' was expected to be refused but it loads now: flip this expectation");
            });
    }
}
