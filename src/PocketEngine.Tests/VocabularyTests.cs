using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Closed vocabularies are enums and are refused at load with the allowed words listed (review plan, A3): CreateCard `tag`, LookAtDeck `remainder`, CopyAttack `copyFrom` and `onUnpayable`.
/// A player measure that takes a name ("handCount:Sweet Honey", "attackUses:Sweets Relay") must name a card or an attack that exists, or it would read 0 for the whole game.
/// </summary>
public static class VocabularyTests
{
    /// <summary>Loads a set of two cards: a Pokemon with an attack named "Real Attack", and an Item whose effects are `effect`. Returns "" when it loads and the whole database validates, else the message.</summary>
    private static string Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""
        { "setId": "q", "setVersion": 1, "cards": [
          { "id": "Q-1", "name": "Real Card", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1,
            "attacks": [ { "id": "r", "name": { "en": "Real Attack" }, "cost": ["fire"], "damage": 10, "effects": [], "text": {} } ], "abilities": [] } },
          { "id": "Q-2", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effect}} ], "text": {} } } ] }
        """);
        try { new CardDatabase().LoadSetFile(path).ValidateEvolutionLinks(); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static string Damage(string count) => $$"""{ "type": "VariableDamage", "target": "activeOpponent", "amount": 10, "per": { "subject": "player", "count": "{{count}}" } }""";

    public static void RegisterAll()
    {
        Test("vocabulary: CreateCard `tag` is an enum - 'rental' loads, anything else is refused and the allowed words are listed", () =>
        {
            Assert.Equal("", Load("""{ "type": "CreateCard", "card": "Real Card", "tag": "rental" }"""), "rental");
            var bad = Load("""{ "type": "CreateCard", "card": "Real Card", "tag": "loan" }""");
            Assert.True(bad.Contains("loan") && bad.Contains("rental"), $"refused, listing the allowed word: {bad}");
        });
        Test("vocabulary: LookAtDeck `remainder` is an enum - bottom and shuffle load, anything else is refused", () =>
        {
            Assert.Equal("", Load("""{ "type": "LookAtDeck", "count": 3, "take": 1, "destination": "hand", "remainder": "shuffle" }"""), "shuffle");
            Assert.Equal("", Load("""{ "type": "LookAtDeck", "count": 3, "filter": { "name": "Real Card" }, "destination": "hand", "remainder": "bottom" }"""), "bottom");
            var bad = Load("""{ "type": "LookAtDeck", "count": 3, "filter": { "name": "Real Card" }, "destination": "hand", "remainder": "top" }""");
            Assert.True(bad.Contains("top") && bad.Contains("bottom") && bad.Contains("shuffle"), $"refused, listing the allowed words: {bad}");
        });
        Test("vocabulary: CopyAttack `copyFrom` and `onUnpayable` are enums - unknown words are refused with the allowed ones listed", () =>
        {
            Assert.Equal("", Load("""{ "type": "CopyAttack", "copyFrom": "opponentPokemon", "onUnpayable": "nothing" }"""), "known words");
            var from = Load("""{ "type": "CopyAttack", "copyFrom": "ownHand" }""");
            Assert.True(from.Contains("ownHand") && from.Contains("opponentHandAndDeck"), $"copyFrom: {from}");
            var unpayable = Load("""{ "type": "CopyAttack", "onUnpayable": "everything" }""");
            Assert.True(unpayable.Contains("everything") && unpayable.Contains("nothing"), $"onUnpayable: {unpayable}");
        });
        Test("vocabulary: a named measure must name a card or an attack that exists (a typo is a load error, not a 0)", () =>
        {
            Assert.Equal("", Load(Damage("handCount:Real Card")), "a real card");
            Assert.Equal("", Load(Damage("handCount:real card")), "names are matched without regard to case");
            Assert.Equal("", Load(Damage("attackUses:Real Attack")), "a real attack");
            Assert.True(Load(Damage("handCount:Real Cad")).Contains("Real Cad"), "a misspelt card is refused, by name");
            Assert.True(Load(Damage("attackUses:Real Attak")).Contains("Real Attak"), "a misspelt attack is refused, by name");
            Assert.True(Load(Damage("handCount:")) != "", "an empty name is refused"); Assert.True(Load(Damage("handCountt:Real Card")) != "", "an unknown measure is refused");
        });
        Test("vocabulary: one table of filter keys - every effect that reads a filter refuses an unknown key (a typo in `name` used to reveal every card), and an effect that reads fewer keys refuses the others", () =>
        {
            Assert.Equal("", Load("""{ "type": "RevealHand", "public": true, "filter": { "name": "Real Card" } }"""), "RevealHand: a known key");
            Assert.True(Load("""{ "type": "RevealHand", "public": true, "filter": { "nmae": "Real Card" } }""").Contains("nmae"), "RevealHand: a misspelt key is refused");
            Assert.True(Load("""{ "type": "SearchRandom", "count": 1, "destination": "hand", "filter": { "cardType": "pokmon" } }""").Contains("pokmon"), "SearchRandom: a misspelt value is refused");
            Assert.True(Load("""{ "type": "Search", "count": 1, "destination": "hand", "filter": { "hpAtMost": "0" } }""") != "", "Search: hpAtMost must be at least 1");
            Assert.Equal("", Load("""{ "type": "Search", "count": 1, "destination": "hand", "filter": { "hpAtMost": "50", "stage": "basic" } }"""), "Search reads every key");
            Assert.True(Load("""{ "type": "LookAtDeck", "count": 3, "destination": "hand", "filter": { "hpAtMost": "50" } }""").Contains("hpAtMost"), "LookAtDeck reads only cardType, stage, type and name");
        });
    }
}
