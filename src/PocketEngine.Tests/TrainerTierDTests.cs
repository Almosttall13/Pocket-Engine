using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Tier D Trainers (design note: claude/trainer-tier-d-design.md): Acerola (MoveDamage `amount`), Hiker and Morty (ArrangeDeckTop), Cheren (an incoming modifier that reads the attacker).</summary>
public static class TrainerTierDTests
{
    private const string Acerola = "A3:A3-148";

    private static CardDefinition Mon(string name, string type, int hp, string? weakness = null) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = new(), RetreatCost = 0, Weakness = weakness },
    };

    private static World Ready(Action<World> setup, params CardDefinition[] extra)
    {
        var w = new World(db =>
        {
            LoadRealCards(db);
            foreach (var m in new[] { Mon("Dummy", "colorless", 1000), Mon("Large", "colorless", 100), Mon("Palossand", "psychic", 120), Mon("Mimikyu", "psychic", 70), Mon("Fragile", "colorless", 100, "psychic") }.Concat(extra)) db.Add(m);
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static CardInstance Play(World w, string player, string key)
    {
        var card = Real(w, player, key, "hand"); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction(player, card.InstanceId, null));
        return card;
    }

    private static void Answer(World w, string player, CardInstance chosen) =>
        w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, chosen.InstanceId)));

    public static IEnumerable<(string, Action)> All()
    {
        // ---- G22 Acerola: "Choose 1 of your Palossand or Mimikyu that has damage on it, and move 40 of its damage to your opponent's Active Pokemon."
        yield return ("Acerola: 40 of the chosen Pokemon's damage moves to the opponent's Active; the rest stays where it was", () =>
        {
            CardInstance mimikyu = null!, foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); foe = Real(w, "p2", "t:Large", "active"); });
            mimikyu.Damage = 60; foe.Damage = 10;
            var card = Play(w, "p1", Acerola);
            Check.Eq(null, w.S.PendingChoice, "one Pokemon qualifies, so there is nothing to choose");
            Check.Eq(20, mimikyu.Damage, "60 - 40"); Check.Eq(50, foe.Damage, "10 + 40");
            Check.Eq(1, w.Log("DamageMoved").Count(), "one move, as for Dusknoir");
            Check.True(w.P1.Discard.Any(c => c.InstanceId == card.InstanceId), "the Supporter is discarded");
        });
        yield return ("Acerola: a Pokemon holding less than 40 damage moves all of it (the owner's ruling) and keeps none - even a single 10", () =>
        {
            foreach (int held in new[] { 30, 10 })
            {
                CardInstance palossand = null!, foe = null!;
                var w = Ready(w => { Real(w, "p1", "t:Large", "active"); palossand = Real(w, "p1", "t:Palossand", "bench"); foe = Real(w, "p2", "t:Large", "active"); });
                palossand.Damage = held; Play(w, "p1", Acerola);
                Check.Eq(0, palossand.Damage, $"{held}: nothing left"); Check.Eq(held, foe.Damage, "what it held, not 40");
            }
        });
        yield return ("Acerola: exactly 40 damage moves all of it; the offer is only a Palossand or Mimikyu with damage on it (an undamaged one and a damaged Pokemon of another name are not choices)", () =>
        {
            CardInstance palossand = null!, mimikyu = null!, clean = null!, large = null!, foe = null!;
            var w = Ready(w =>
            {
                large = Real(w, "p1", "t:Large", "active"); palossand = Real(w, "p1", "t:Palossand", "bench"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); clean = Real(w, "p1", "t:Mimikyu", "bench");
                foe = Real(w, "p2", "t:Large", "active");
            });
            large.Damage = 50; palossand.Damage = 40; mimikyu.Damage = 90 - 30;
            Play(w, "p1", Acerola);
            var offered = w.S.PendingChoice!.Candidates.Select(c => c.Id).ToList();
            Check.Eq(2, offered.Count, "Palossand and the damaged Mimikyu only");
            Answer(w, "p1", palossand);
            Check.Eq(0, palossand.Damage); Check.Eq(40, foe.Damage); Check.Eq(60, mimikyu.Damage, "the Pokemon that was not chosen is untouched"); Check.Eq(50, large.Damage); Check.Eq(0, clean.Damage);
        });
        yield return ("Acerola: moved damage is not dealt - the opponent's Weakness does not add to it", () =>
        {
            CardInstance mimikyu = null!, foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); foe = Real(w, "p2", "t:Fragile", "active"); });
            mimikyu.Damage = 50; Play(w, "p1", Acerola);
            Check.Eq(40, foe.Damage, "40, not 40 + the Weakness bonus");
        });
        yield return ("Acerola: the moved damage can Knock the opponent's Active Out, and the points are Acerola's player's", () =>
        {
            CardInstance mimikyu = null!, foe = null!;
            var w = Ready(w => { Real(w, "p1", "t:Large", "active"); mimikyu = Real(w, "p1", "t:Mimikyu", "bench"); foe = Real(w, "p2", "t:Large", "active"); Real(w, "p2", "t:Large", "bench"); });
            mimikyu.Damage = 60; foe.Damage = 70; Play(w, "p1", Acerola);
            Check.Eq(1, w.P1.Points, "a point for the player who played Acerola");
            Check.True(w.P2.Discard.Any(c => c.InstanceId == foe.InstanceId), "the Knocked Out Pokemon is in its owner's discard pile");
        });
        yield return ("Acerola: with no Palossand or Mimikyu that has damage on it the Supporter cannot be played", () =>
        {
            var w = Ready(w => { Real(w, "p1", "t:Mimikyu", "active"); Real(w, "p1", "t:Large", "bench").Damage = 30; Real(w, "p2", "t:Large", "active"); });
            var card = Real(w, "p1", Acerola, "hand"); w.Engine.RebaselineInvariants();
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId, null)));
        });
        yield return ("MoveDamage `amount`: a positive number loads; zero, a negative number and a reference are refused (Dusknoir, which moves all, has none)", () =>
        {
            string Card(string body) => $$"""{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "T", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "MoveDamage", "target": "chooseOwn", "destination": "activeOpponent", {{body}} } ], "text": {} } } ] }""";
            void Load(string body) { var p = Path.GetTempFileName(); File.WriteAllText(p, Card(body)); try { new CardDatabase().LoadSetFile(p); } finally { File.Delete(p); } }
            Load("\"amount\": 40");
            Check.Throws<InvalidDataException>(() => Load("\"amount\": 0"));
            Check.Throws<InvalidDataException>(() => Load("\"amount\": -10"));
            Check.Throws<JsonException>(() => Load("\"amount\": 40.5")); // the card reader already refuses a fraction
            Check.Throws<InvalidDataException>(() => Load("\"amount\": { \"ref\": \"x\", \"of\": \"count\" }"));
        });
    }
}
