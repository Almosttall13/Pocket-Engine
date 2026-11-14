using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, Phase 2: the audit of the 95 Trainer names not yet encoded. One probe per card whose tier (docs/trainer-coverage-plan.md) is "T2 probe first" or "T3 gap", and one control per
/// family of "T1 ready". Same method as <see cref="A3aB3aProbeTests"/>: the most natural encoding of the printed text (the dataset's own words), through the real loader. `RefusedWith` null: the loader should
/// accept it; "*": it should refuse it. THE EXPECTATION WAS WRITTEN BEFORE THE FIRST RUN. A probe that loads says only that the encoding LOADS: "loads is not works" (Round 3 found five such cards), so a
/// card that loads still needs its behavior row. A refusal is the gap, and the message says what is missing.
/// Nothing here is a card in `data/cards`; the Id is the probe's own (T2 = P, T3 = G, control = C).
/// </summary>
public static class TrainerProbeTests
{
    private sealed record Probe(string Id, string Card, string Template, string CardJson, string? RefusedWith);

    private static string Trainer(string kind, string effects) =>
        $$"""{ "id": "X-1", "name": "TrainerProbe", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effects}} ], "text": {} } }""";

    private static string Chooser(string mode) => mode == "random" ? "" : ", \"chooser\": \"controller\"";

    private static string Pick(string entity, string zone, string owner, string filters = "", int n = 1, string mode = "choose") =>
        $$"""{ "query": { "entity": "{{entity}}", "zone": { "location": {{zone}} }, "owner": "{{owner}}"{{(filters == "" ? "" : $", \"filters\": [ {filters} ]")}} }, "selection": { "cardinality": { "mode": "exactly", "value": {{n}} }, "selectionMode": "{{mode}}"{{Chooser(mode)}} } }""";

    private static string PickAll(string entity, string zone, string owner, string filters = "") =>
        $$"""{ "query": { "entity": "{{entity}}", "zone": { "location": {{zone}} }, "owner": "{{owner}}"{{(filters == "" ? "" : $", \"filters\": [ {filters} ]")}} }, "selection": { "cardinality": { "mode": "all" } } }""";

    private const string Both = "[\"active\", \"bench\"]";

    private static readonly Probe[] Probes =
    {
        // ================= T2: probe first =================
        new("P01", "Pokémon Communication", "Choose a Pokemon in your hand and switch it with a random Pokemon in your deck. (reading: shuffle the chosen one in, then draw a random Pokemon; the order risk is a behavior question)",
            Trainer("item", $$"""{ "type": "ShuffleIntoDeck", "target": {{Pick("card", "\"hand\"", "self", """{ "check": "cardType", "value": "pokemon" }""")}} }, { "type": "SearchRandom", "filter": { "cardType": "pokemon" }, "count": 1, "destination": "hand" }"""), null),
        new("P02", "Maintenance", "Shuffle 2 cards from your hand into your deck. Draw a card. If you can't shuffle in 2 cards, you can't use this card. (the 'can't use' is `required` on the chosen cards: a failed `condition` does NOT make a Trainer unplayable; FIRST RUN used a condition and the card was played anyway)",
            Trainer("item", $$"""{ "type": "ShuffleIntoDeck", "target": {{Pick("card", "\"hand\"", "self", "", 2).Replace("\"chooser\": \"controller\"", "\"chooser\": \"controller\", \"required\": true")}} }, { "type": "Draw", "amount": 1 }"""), null),
        new("P03", "Nasty Notice", "Your opponent discards cards from their hand until they have 4 cards in their hand. (the count is hand size minus 4)",
            Trainer("item", $$"""{ "type": "Discard", "target": { "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "opponent" }, "selection": { "cardinality": { "mode": "exactly", "value": { "op": "difference", "args": [ { "subject": "opponent", "count": "handSize" }, 4 ] } }, "selectionMode": "choose", "chooser": "opponent" } } }"""), "*"),
        new("P04", "Field Blower", "Discard a Pokemon Tool card from a Pokemon (yours or your opponent's), or discard a Stadium card in play. (one choice across two kinds of card)",
            Trainer("item", $$"""{ "type": "Discard", "target": { "query": { "entity": ["tool", "stadium"], "zone": { "location": "inPlay" }, "owner": "any" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } }"""), "*"),
        new("P05", "Team Rocket's Thieving Machine", "Put a random Item card, except any Team Rocket's Thieving Machine, from your opponent's discard pile into your hand. (FIRST RUN: loads, predicted refused. It loads but the exception has no place in the filter, and whether `target` moves the READ to the opponent's discard pile is a behavior question)",
            Trainer("item", """{ "type": "SearchRandom", "target": "allOpponent", "source": "discard", "filter": { "cardType": "item" }, "count": 1, "destination": "hand" }"""), null),
        new("P06", "Genome Converter Y", "Move all [P] Energy from 1 of your Benched [P] Pokemon to your Mega Mewtwo Y ex in the Active Spot.",
            Trainer("item", """{ "type": "MoveEnergy", "source": "benchSelf", "filter": { "type": "psychic" }, "destination": "activeSelf", "energyType": "psychic", "amount": "all", "condition": [ { "subject": "activeSelf", "check": "name", "value": "Mega Mewtwo Y ex" } ] }"""), null),
        new("P07a", "Steel Apron", "The [M] Pokemon: takes -10 from the opponent's attacks, and can't be affected by any Special Conditions. (the two standing halves)",
            Trainer("tool", """{ "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -10, "duration": "permanent", "condition": [ { "subject": "self", "check": "type", "value": "metal" } ] }, { "type": "Denial", "deny": "specialCondition", "binding": "instance", "target": "self", "condition": [ { "subject": "self", "check": "type", "value": "metal" } ] }"""), null),
        new("P07b", "Steel Apron", "... and recovers from all Special Conditions (the moment the Tool is attached). There is no trigger for 'when attached'.",
            Trainer("tool", """{ "type": "Reaction", "on": "toolAttached", "then": [ { "type": "RemoveStatus", "target": "self" } ] }"""), "*"),
        new("P08", "Dark Pendant", "If the [D] Pokemon this is attached to is in the Active Spot and is damaged by an attack, your opponent reveals a random card from their hand and shuffles it into their deck.",
            Trainer("tool", $$"""{ "type": "Reaction", "on": "damaged", "binding": "instance", "condition": [ { "subject": "self", "check": "type", "value": "darkness" }, { "subject": "self", "check": "zone", "value": "active" } ], "then": [ { "type": "ShuffleIntoDeck", "public": true, "target": {{Pick("card", "\"hand\"", "opponent", "", 1, "random")}} } ] }"""), null),
        new("P09", "Heavy Helmet", "If the Pokemon this card is attached to has a Retreat Cost of 3 or more, it takes -20 damage from attacks from your opponent's Pokemon. (G13 BUILT: now loads)",
            Trainer("tool", """{ "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -20, "duration": "permanent", "condition": [ { "subject": "self", "check": "retreatCost", "operator": ">=", "value": 3 } ] }"""), null),
        new("P10", "Protective Poncho", "As long as the Pokemon this card is attached to is on your Bench, prevent all damage done to that Pokemon by your opponent's attacks and Abilities. (same shape as the C2 Stadium R20)",
            Trainer("tool", """{ "type": "DamageModifier", "direction": "incoming", "binding": "instance", "target": "self", "amount": -9999, "duration": "permanent", "condition": [ { "subject": "self", "check": "zone", "value": "bench" } ] }"""), null),
        new("P11", "Sitrus Berry", "At the end of each turn, if the Pokemon has half of its maximum HP or less remaining, heal 30 damage from it. If you do, discard this card. (half of the maximum)",
            Trainer("tool", """{ "type": "Reaction", "on": "endOfTurn", "binding": "instance", "condition": [ { "subject": "self", "check": "remainingHp", "operator": "<=", "value": { "op": "half", "args": [ { "subject": "self", "count": "maxHp" } ] } } ], "then": [ { "type": "Heal", "amount": 30, "target": "self", "id": "h" }, { "type": "Discard", "target": { "query": { "entity": "tool", "zone": { "location": "attached" }, "owner": "self", "filters": [ { "check": "isSource" } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } }, "condition": [ { "check": "ran", "ref": "h" } ] } ] }"""), "*"),
        new("P12", "Cheren", "During your opponent's next turn, all of your Watchog and Stoutland take -100 damage from attacks from your opponent's Pokemon ex. (the attacker is an ex)",
            Trainer("supporter", """{ "type": "DamageModifier", "direction": "incoming", "binding": "team", "target": "allSelf", "amount": -100, "duration": "opponentNextTurn", "condition": [ { "subject": "self", "check": "name", "value": ["Watchog", "Stoutland"] }, { "subject": { "ref": "attacker" }, "check": "isEx" } ] }"""), "*"),
        new("P13", "Irida", "Heal 40 damage from each of your Pokemon that has any [W] Energy attached.",
            Trainer("supporter", $$"""{ "type": "Heal", "amount": 40, "target": {{PickAll("pokemon", Both, "self", """{ "check": "energyAttached", "operator": ">=", "value": 1, "energyType": "water" }""")}} }"""), null),
        new("P14", "Iono", "Each player shuffles the cards in their hand into their deck, then draws that many cards. (the count of what was shuffled)",
            Trainer("supporter", """{ "type": "ShuffleHandIntoDeck", "target": "self", "id": "mine" }, { "type": "ShuffleHandIntoDeck", "target": "allOpponent", "id": "theirs" }, { "type": "Draw", "target": "self", "amount": { "ref": "mine", "of": "count" } }, { "type": "Draw", "target": "allOpponent", "amount": { "ref": "theirs", "of": "count" } }"""), "*"),
        new("P15", "Acerola", "Choose 1 of your Palossand or Mimikyu that has damage on it, and move 40 of its damage to your opponent's Active Pokemon.",
            Trainer("supporter", $$"""{ "type": "MoveDamage", "amount": 40, "target": {{Pick("pokemon", Both, "self", """{ "check": "name", "value": ["Palossand", "Mimikyu"] }, { "check": "damage", "operator": ">", "value": 0 }""")}}, "destination": "activeOpponent" }"""), "*"),
        new("P16", "Lana", "You can use this card only if you have Araquanid in play. Switch in 1 of your opponent's Benched Pokemon to the Active Spot.",
            Trainer("supporter", """{ "type": "Switch", "target": "activeOpponent", "chooser": "controller", "condition": [ { "subject": "player", "check": "pokemonInPlay", "value": ["Araquanid"] } ] }"""), null),
        new("P17", "Piers", "You can use this card only if you have Galarian Obstagoon in play. Discard 2 random Energy from your opponent's Active Pokemon.",
            Trainer("supporter", """{ "type": "EnergyDiscard", "target": "activeOpponent", "energyType": "random", "amount": 2, "condition": [ { "subject": "player", "check": "pokemonInPlay", "value": ["Galarian Obstagoon"] } ] }"""), null),
        new("P18", "Juggler", "You can use this card only if your Pokemon in play have 3 or more different types of Energy attached. Move all Energy from each of your Benched Pokemon to your Active Pokemon.",
            Trainer("supporter", """{ "type": "MoveEnergy", "source": "benchSelf", "destination": "activeSelf", "energyType": "all", "amount": "all", "condition": [ { "subject": "player", "check": "distinctTypes", "operator": ">=", "value": 3 } ] }"""), null),
        new("P19", "Psychic", "You can use this card only if your Pokemon in the Active Spot has the Psychic attack. (a check on an attack's NAME) (G16 BUILT: now loads)",
            Trainer("supporter", """{ "type": "MoveEnergy", "source": "benchOpponent", "destination": "activeOpponent", "energyType": "random", "amount": 1, "condition": [ { "subject": "activeSelf", "check": "hasAttack", "value": "Psychic" } ] }"""), null),
        new("P20", "Serena", "Put a random Mega Evolution Pokemon ex from your deck into your hand.",
            Trainer("supporter", """{ "type": "SearchRandom", "filter": { "cardType": "pokemon", "mega": "true" }, "count": 1, "destination": "hand" }"""), "*"),
        new("P21", "Calem", "Draw a card for each Mega Evolution Pokemon ex in play (both yours and your opponent's).",
            Trainer("supporter", """{ "type": "Draw", "per": { "subject": "player", "count": "pokemonInPlay", "filter": { "mega": "true" } } }"""), "*"),
        new("P22", "Team Star Grunt", "Discard a random Energy from among the Energy attached to all of your opponent's Pokemon that have an Ability. (G15 BUILT: now loads)",
            Trainer("supporter", $$"""{ "type": "EnergyDiscard", "target": {{PickAll("pokemon", Both, "opponent", """{ "check": "hasAbility" }""")}}, "energyType": "random", "amount": 1 }"""), null),
        new("P23a", "Team Rocket's Researcher", "Flip a coin until you get tails. For each heads, put a random Pokemon that has 'Team Rocket' in its name from your deck into your hand. (a name that CONTAINS a word)",
            Trainer("supporter", """{ "type": "FlipCoins", "coins": "untilTails", "perHeads": [ { "type": "SearchRandom", "filter": { "cardType": "pokemon", "nameContains": "Team Rocket" }, "count": 1, "destination": "hand" } ] }"""), "*"),
        new("P23b", "Team Rocket's Researcher", "... the same with an explicit list of the names that contain it (a list has to be kept up to date by hand).",
            Trainer("supporter", """{ "type": "FlipCoins", "coins": "untilTails", "perHeads": [ { "type": "SearchRandom", "filter": { "cardType": "pokemon", "name": ["Team Rocket's Mewtwo ex", "Team Rocket's Articuno", "Team Rocket's Nidoking"] }, "count": 1, "destination": "hand" } ] }"""), null),
        new("P24", "Elesa", "Return all Pokemon Tools attached to each Pokemon (both yours and your opponent's) to their owner's hand.",
            Trainer("supporter", $$"""{ "type": "Discard", "destination": "hand", "target": {{PickAll("tool", "\"attached\"", "any")}} }"""), "*"),
        new("P25", "Morty", "For each of your [P] Pokemon in play, look at that many cards from the top of your OPPONENT's deck and put them back in any order.",
            Trainer("supporter", """{ "type": "ArrangeDeckTop", "target": "allOpponent", "count": { "subject": "player", "count": "pokemonInPlay", "filter": { "type": "psychic" } } }"""), "*"),
        new("P26", "Hiker", "For each of your [F] Pokemon in play, look at that many cards from the top of your deck and put them back in any order.",
            Trainer("supporter", """{ "type": "ArrangeDeckTop", "count": { "subject": "player", "count": "pokemonInPlay", "filter": { "type": "fighting" } } }"""), "*"),
        new("P27", "Silver", "Your opponent reveals their hand. Choose a Supporter card you find there and shuffle it into your opponent's deck.",
            Trainer("supporter", $$"""{ "type": "RevealHand", "target": "allOpponent", "public": true }, { "type": "ShuffleIntoDeck", "public": true, "target": {{Pick("card", "\"hand\"", "opponent", """{ "check": "cardType", "value": "supporter" }""")}} }"""), null),
        new("P28", "Skyla", "Switch your Active Stage 1 Pokemon with 1 of your Benched Pokemon. (a Switch resolves a side and ignores a filter, so the Stage is a condition)",
            Trainer("supporter", """{ "type": "Switch", "target": "activeSelf", "chooser": "controller", "condition": [ { "subject": "activeSelf", "check": "stage", "value": "stage1" } ] }"""), null),

        // ================= T3: the gaps found by reading the engine =================
        new("G1", "Lucky Ice Pop", "Heal 20 from your Active. If you healed any damage in this way, flip a coin. If heads, put this card into your hand instead of the discard pile.",
            Trainer("item", """{ "type": "Heal", "amount": 20, "target": "activeSelf", "id": "h" }, { "type": "FlipCoins", "coins": 1, "condition": [ { "check": "ran", "ref": "h" } ], "onHeads": [ { "type": "ReturnTrainerToHand" } ] }"""), "*"),
        new("G2", "Eevee Bag", "Choose 1: (1) this turn your Pokemon that evolve from Eevee do +10; (2) heal 20 from each of your Pokemon that evolve from Eevee.",
            Trainer("item", """{ "type": "Choose", "options": [ [ { "type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": "activeOpponent", "amount": 10, "duration": "thisTurn" } ], [ { "type": "Heal", "amount": 20, "target": "allSelf" } ] ] }"""), "*"),
        new("G3", "Bounded Field", "Apply the opponent's Active Pokemon's Weakness as x2 for damage from attacks of non-Mega ex Pokemon. (DEFERRED by D3; probed once so the register row is evidence)",
            Trainer("stadium", """{ "type": "WeaknessModifier", "multiplier": 2, "binding": "global" }"""), "*"),
        new("G4", "Kiawe", "Choose 1 of your Alolan Marowak or Turtonator. Take 2 [R] Energy from your Energy Zone and attach it to that Pokemon. Your turn ends.",
            Trainer("supporter", $$"""{ "type": "AttachEnergy", "amount": 2, "energyType": "fire", "target": {{Pick("pokemon", Both, "self", """{ "check": "name", "value": ["Alolan Marowak", "Turtonator"] }""")}} }, { "type": "EndTurn" }"""), "*"),
        new("G5", "Rescue Scarf", "If the Pokemon is Knocked Out by damage from an attack, put it into your hand instead of the discard pile.",
            Trainer("tool", """{ "type": "Reaction", "on": "knockedOut", "binding": "instance", "then": [ { "type": "KnockoutDestination", "destination": "hand" } ] }"""), "*"),
        new("G6", "Drayden", "During this turn, 1 of your opponent's Pokemon is chosen 1 more time for the Draco Meteor attack used by your Pokemon.",
            Trainer("supporter", """{ "type": "ExtraRandomPick", "attackId": "draco-meteor", "amount": 1, "duration": "thisTurn" }"""), "*"),
        new("G7", "Team Rocket's Boss", "Look at your opponent's hand and put any number of Basic Pokemon you find there onto your opponent's Bench. (FIRST RUN: loads, predicted refused; the PLAY check shows it does nothing)",
            Trainer("supporter", """{ "type": "RevealHand", "target": "allOpponent" }, { "type": "PutOnBench", "target": { "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "opponent", "filters": [ { "check": "stage", "value": "basic" } ] }, "selection": { "cardinality": { "mode": "playerChoice", "min": 0, "max": 3 }, "selectionMode": "choose", "chooser": "controller" } } }"""), null),
        new("G8", "Electric Generator", "Flip a coin. If heads, take a [L] Energy from your Energy Zone and attach it to 1 of your Benched [L] Pokemon. (flip first, as printed: U01)",
            Trainer("item", $$"""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "AttachEnergy", "amount": 1, "energyType": "lightning", "target": {{Pick("pokemon", "[\"bench\"]", "self", """{ "check": "type", "value": "lightning" }""")}} } ] }"""), "*"),

        // ================= Controls from T1 (one per family; all expected to load) =================
        new("C1", "Fishing Net", "Put 1 random Basic [W] Pokemon from your discard pile into your hand.",
            Trainer("item", """{ "type": "SearchRandom", "source": "discard", "filter": { "cardType": "pokemon", "stage": "basic", "type": "water" }, "count": 1, "destination": "hand" }"""), null),
        new("C2", "Cynthia", "During this turn, attacks used by your Garchomp or Togekiss do +50 damage to your opponent's Active Pokemon.",
            Trainer("supporter", """{ "type": "DamageModifier", "direction": "outgoing", "binding": "team", "target": "activeOpponent", "amount": 50, "duration": "thisTurn", "condition": [ { "subject": "self", "check": "name", "value": ["Garchomp", "Togekiss"] } ] }"""), null),
        new("C3", "Mallow", "Heal all damage from your Shiinotic or Tsareena. If you healed, discard all Energy from it.",
            Trainer("supporter", $$"""{ "type": "Heal", "amount": 999, "id": "h", "target": {{Pick("pokemon", Both, "self", """{ "check": "name", "value": ["Shiinotic", "Tsareena"] }""")}} }, { "type": "EnergyDiscard", "target": { "ref": "h", "of": "target" }, "energyType": "all", "amount": "all", "condition": [ { "check": "resultCount", "ref": "h", "operator": ">", "value": 0 } ] }"""), null),
        new("C4", "Leaf Cape", "The [G] Pokemon this card is attached to gets +30 HP.",
            Trainer("tool", """{ "type": "HpModifier", "amount": 30, "binding": "instance", "condition": [ { "subject": "self", "check": "type", "value": "grass" } ] }"""), null),
        new("C5", "Leftovers", "At the end of each turn, heal 20 damage from the Pokemon this card is attached to.",
            Trainer("tool", """{ "type": "Reaction", "on": "endOfTurn", "binding": "instance", "then": [ { "type": "Heal", "amount": 20, "target": "self" } ] }"""), null),
    };

    private static string? TryLoad(string cardJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{cardJson}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return null; }
        catch (Exception ex) { return ex.Message.Replace("\n", " "); }
        finally { File.Delete(path); }
    }

    // ------------------------------------------------------------------ play checks: "loads is not works"
    // Written BEFORE the first run, for the loaded probes where the printed text has a clause the loader cannot see. Each says what the card must DO.

    private static string Item(int n) => $$"""{ "id": "X-{{n}}", "name": "Filler{{n}}", "cardType": "trainer", "trainer": { "kind": "item", "effects": [], "text": {} } }""";

    /// <summary>A world where the probe card (id X-1, key "probe:X-1") and fillers X-2..X-3 exist.</summary>
    private static World ProbeWorld(string cardJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{cardJson}}, {{Item(2)}}, {{Item(3)}} ] }""");
        try { return NewWorld(db => { db.Add(World.Mon("Dummy", "colorless", 2000)); db.LoadSetFile(path); }); }
        finally { File.Delete(path); }
    }

    private static void Play(World w, CardInstance card)
    {
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    private static Probe ProbeById(string id) => Probes.First(p => p.Id == id);
    private static string CardJsonOf(string id) => ProbeById(id).CardJson;

    private static IEnumerable<(string, Action)> PlayChecks()
    {
        yield return ("trainer probe PLAY P05 (Thieving Machine) GAP G9: it loads but reads MY discard pile, not the opponent's", () =>
        {
            var w = ProbeWorld(CardJsonOf("P05"));
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 3; i++) Real(w, "p1", "t:Dummy", "deck");
            var mine = new CardInstance("probe:X-2", "p1"); var theirs = new CardInstance("probe:X-3", "p2");
            w.P1.Discard.Add(mine); w.P2.Discard.Add(theirs);
            var card = Real(w, "p1", "probe:X-1", "hand");
            Play(w, card);
            Console.WriteLine($"# DIAG P05 p1hand=[{string.Join(",", w.P1.Hand.Select(c => c.DefinitionKey))}] p1disc=[{string.Join(",", w.P1.Discard.Select(c => c.DefinitionKey))}] p2disc=[{string.Join(",", w.P2.Discard.Select(c => c.DefinitionKey))}] pending={w.S.PendingChoice != null}");
            // FIRST RUN (expectation: it takes the opponent's Item): it took MY OWN Item. `target` is ignored when `source` is the discard pile. GAP G9: flip these two lines when it is built.
            Check.True(w.P1.Hand.Any(c => c.InstanceId == mine.InstanceId), "GAP G9: today the card takes an Item from MY discard pile");
            Check.True(w.P2.Discard.Any(c => c.InstanceId == theirs.InstanceId), "GAP G9: the opponent's discard pile is untouched");
        });

        yield return ("trainer probe PLAY G7 (Team Rocket's Boss) GAP: it loads but puts nothing on the Bench (PutOnBench reads only a discard pile or a deck)", () =>
        {
            var w = ProbeWorld(CardJsonOf("G7"));
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            Real(w, "p2", "t:Dummy", "hand"); Real(w, "p2", "t:Dummy", "hand");
            var card = Real(w, "p1", "probe:X-1", "hand");
            int mine = w.P1.Bench.Count, theirs = w.P2.Bench.Count;
            Play(w, card);
            Console.WriteLine($"# DIAG G7 p1bench={w.P1.Bench.Count} p2bench={w.P2.Bench.Count} p2hand={w.P2.Hand.Count} p1hand={w.P1.Hand.Count} pending={w.S.PendingChoice != null}");
            // FIRST RUN (expectation: the Basics reach the opponent's Bench): nothing happens and no question is asked. PutOnBench reads only a discard pile or a deck. GAP G7: flip when built.
            Check.Eq(mine, w.P1.Bench.Count, "my Bench is unchanged");
            Check.Eq(theirs, w.P2.Bench.Count, "GAP G7: today the opponent's Bench gets nothing");
        });

        yield return ("trainer probe PLAY G7b (Boss, own-hand control) GAP: the same PutOnBench over MY hand does nothing either: the hand is not a source", () =>
        {
            var w = ProbeWorld(CardJsonOf("G7").Replace("\"owner\": \"opponent\"", "\"owner\": \"self\""));
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            Real(w, "p1", "t:Dummy", "hand"); Real(w, "p1", "t:Dummy", "hand");
            var card = Real(w, "p1", "probe:X-1", "hand");
            Play(w, card);
            foreach (var variant in new[] { ("exactly 1", "\"mode\": \"playerChoice\", \"min\": 0, \"max\": 3", "\"mode\": \"exactly\", \"value\": 1"), ("no filter", "{ \"check\": \"stage\", \"value\": \"basic\" }", "{ \"check\": \"name\", \"value\": \"Dummy\" }") })
            {
                var w2 = ProbeWorld(CardJsonOf("G7").Replace("\"owner\": \"opponent\"", "\"owner\": \"self\"").Replace(variant.Item2, variant.Item3));
                Real(w2, "p1", "t:Dummy", "active"); Real(w2, "p2", "t:Dummy", "active"); Real(w2, "p1", "t:Dummy", "hand"); var c2 = Real(w2, "p1", "probe:X-1", "hand"); Play(w2, c2);
                Console.WriteLine($"# DIAG G7 variant [{variant.Item1}] p1bench={w2.P1.Bench.Count}");
            }
            Console.WriteLine($"# DIAG G7b p1bench={w.P1.Bench.Count} pending={w.S.PendingChoice != null}");
            Check.Eq(0, w.P1.Bench.Count, "GAP G7: even over MY hand nothing reaches the Bench, so it is the source zone, not the opponent's side");
        });

        yield return ("trainer probe PLAY P13 (Irida): only the Pokemon with Water Energy attached are healed", () =>
        {
            var w = ProbeWorld(CardJsonOf("P13"));
            var withWater = Real(w, "p1", "t:Dummy", "active", "water"); var without = Real(w, "p1", "t:Dummy", "bench", "fire"); Real(w, "p2", "t:Dummy", "active");
            withWater.Damage = 60; without.Damage = 60;
            var card = Real(w, "p1", "probe:X-1", "hand");
            Play(w, card);
            Check.Eq(20, withWater.Damage, "40 healed from the Pokemon with Water Energy");
            Check.Eq(60, without.Damage, "nothing healed from the Pokemon without");
        });

        yield return ("trainer probe PLAY P02 (Maintenance) GAP G10: `required` counts the Trainer itself in the hand, so it is offered with one other card", () =>
        {
            var w = ProbeWorld(CardJsonOf("P02"));
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); for (int i = 0; i < 3; i++) Real(w, "p1", "t:Dummy", "deck");
            Real(w, "p1", "t:Dummy", "hand");
            var card = Real(w, "p1", "probe:X-1", "hand");
            w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            bool offered = w.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);
            var w0 = ProbeWorld(CardJsonOf("P02")); Real(w0, "p1", "t:Dummy", "active"); Real(w0, "p2", "t:Dummy", "active"); for (int i = 0; i < 3; i++) Real(w0, "p1", "t:Dummy", "deck");
            var alone = Real(w0, "p1", "probe:X-1", "hand"); w0.Engine.RebaselineInvariants(); w0.S.ActivePlayerId = "p1"; w0.S.Phase = TurnPhase.Action;
            Console.WriteLine($"# DIAG P02 offered with 1 other card: {offered}; offered with NO other card: {w0.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == alone.InstanceId)}");
            Check.True(offered, "GAP G10: today Maintenance IS offered with one other card in hand: the card being played counts as one of the two cards it asks for (with no other card it is not offered). Flip when built");
        });
    }

    public static IEnumerable<(string, Action)> All()
    {
        foreach (var t in PlayChecks()) yield return t;
        foreach (var probe in Probes)
            yield return ($"trainer probe {probe.Id} ({probe.Card}) {(probe.RefusedWith == null ? "loads" : "is refused (gap)")}", () =>
            {
                var error = TryLoad(probe.CardJson);
                Console.WriteLine($"#   {probe.Id} {probe.Card}: {(error == null ? "loads" : "refused: " + (error.Length > 500 ? error[..500] : error))}");
                if (probe.RefusedWith == null) Check.True(error == null, $"'{probe.Template}' should load but the loader says: {error}");
                else if (probe.RefusedWith == "*") Check.True(error != null, $"'{probe.Template}' was expected to be refused but it loads now: flip this expectation");
                else Check.True(error != null && error.Contains(probe.RefusedWith, StringComparison.OrdinalIgnoreCase),
                    $"'{probe.Template}' was expected to be refused ({probe.RefusedWith}) but the loader says: {error ?? "nothing - it loads now"}");
            });
    }
}
