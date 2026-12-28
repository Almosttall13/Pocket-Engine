using System.Globalization;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The prepared matches of Milestone 7 A3 and Milestone 9 E2: each is an attack or an Ability of player A on a table made by hand, played by the real engine, as the boards one player is sent before
/// and after it. The portable tests check the order of their plans, and the client's checks (which link this file) play them on the drawn table.
/// </summary>
internal static class MotionScenes
{
    public const string Bulbasaur = "A1:A1-001", Pinsir = "A1:A1-026", Charmander = "A1:A1-033", Squirtle = "A1:A1-053", ArticunoEx = "A1:A1-084", Pikachu = "A1:A1-094", Grimer = "A1:A1-174",
        Butterfree = "A1:A1-007", Hypno = "A1:A1-125", MegaMewtwoYEx = "P-C:P-C-002",
        Pincurchin = "A1:A1-112", Kricketune = "A2:A2-014", Volcarona = "C2:C2-011", Greninja = "A1:A1-089",
        Ivysaur = "A1:A1-002", Research = "P-A:P-A-007", StartingPlains = "B2:B2-154", HeavyHelmet = "B1:B1-219";

    public static IReadOnlyList<string> Names { get; } = ["weakness", "bench-damage", "double-knockout", "coins", "poison", "last-point", "recovery", "many-coins", "ability-heal", "ability-coin", "burn", "paralysis", "confusion", "ability-hit"];

    /// <summary>The same for cards that player A plays from the hand: what the energy effects of Milestone 9 E1 belong to, beside attacks.</summary>
    public static IReadOnlyList<string> Played { get; } = ["evolve", "evolve-bench", "trainer", "stadium", "tool"];

    public sealed record Scene(string Name, BattlefieldPresentation Before, BattlefieldPresentation After);

    public static Scene Play(string name, string viewer, CardDatabase cards, Ruleset rules, string culture = "en")
    {
        var events = new EventBus();
        // With seed 4, the attack that flips two coins gets one heads.
        var engine = new RulesEngine(rules, cards, events, new Rng(4)) { AllowScenarios = true };
        List<DeckListEntry> deck = [new(Bulbasaur, 20)];
        engine.StartGameState("motion-" + name, [new("A", ["grass"], deck), new("B", ["fire"], deck)], 3, DeckRules.Scenario);
        foreach (var p in engine.State.Players.Values) { p.Hand.Clear(); p.Deck.Clear(); p.Discard.Clear(); p.Bench.Clear(); p.Active = null; p.SetupReady = true; p.TurnsTaken = 3; }
        int made = 0;
        CardInstance Put(string player, string key, string zone)
        {
            var card = CardInstance.Restore("m-" + (++made).ToString(CultureInfo.InvariantCulture), key, player); var p = engine.State.Player(player);
            card.TurnPlayed = 1;
            switch (zone) { case "hand": p.Hand.Add(card); break; case "deck": p.Deck.Add(card); break; case "bench": p.Bench.Add(card); break; default: p.Active = card; break; }
            return card;
        }
        var attacker = Put("A", name switch { "weakness" or "recovery" => Pikachu, "coins" => Pinsir, "poison" => Grimer, "last-point" or "evolve" => Bulbasaur,
            "many-coins" => MegaMewtwoYEx, "ability-heal" => Butterfree, "ability-coin" => Hypno, "ability-hit" => Greninja, "burn" => Volcarona, "paralysis" => Pincurchin, "confusion" => Kricketune, _ => ArticunoEx }, "active");
        attacker.AttachedEnergy.AddRange(name switch { "weakness" or "recovery" => ["lightning"], "coins" => ["grass", "grass"], "poison" => ["darkness"], "last-point" => ["grass", "grass"],
            "many-coins" => [.. Enumerable.Repeat("psychic", 8)], "ability-heal" or "ability-coin" or "ability-hit" or "evolve" => [], "burn" => ["fire", "fire"], "paralysis" => ["lightning", "lightning"], "confusion" => ["grass", "grass"], _ => (string[])["water", "water", "water"] });
        var benched = Put("A", name == "evolve-bench" ? Bulbasaur : Squirtle, "bench");
        var target = Put("B", name is "weakness" ? Squirtle : name is "bench-damage" or "double-knockout" or "last-point" or "many-coins" ? ArticunoEx : Charmander, "active");
        target.AttachedEnergy.Add("fire");
        var first = Put("B", Squirtle, "bench"); var second = Put("B", Pikachu, "bench");
        switch (name)
        {
            case "double-knockout": first.Damage = second.Damage = 50; break;
            // Two points at once, which end the match.
            case "last-point": target.Damage = 110; engine.State.Player("A").Points = rules.Win.PointsToWin - 2; break;
            case "ability-heal": attacker.Damage = 50; break;
            // At the Checkup each player flips for Burned, and B for Asleep as well.
            case "recovery": attacker.StatusConditions.Add(Model.StatusCondition.Burned); target.StatusConditions.Add(Model.StatusCondition.Burned); target.StatusConditions.Add(Model.StatusCondition.Asleep); break;
        }
        foreach (string player in new[] { "A", "B" })
        {
            for (int i = 0; i < 5; i++) Put(player, Pikachu, "deck");
            Put(player, Bulbasaur, "hand"); Put(player, Charmander, "hand");
        }
        var played = name switch { "evolve" or "evolve-bench" => Put("A", Ivysaur, "hand"), "trainer" => Put("A", Research, "hand"), "stadium" => Put("A", StartingPlains, "hand"), "tool" => Put("A", HeavyHelmet, "hand"), _ => null };
        var s = engine.State;
        s.Status = GameStatus.InProgress; s.Phase = TurnPhase.Action; s.TurnNumber = 7; s.ActivePlayerId = "A";
        engine.RebaselineInvariants();

        var words = CultureInfo.GetCultureInfo(culture);
        var projector = new BattlefieldProjector(cards, rules, words); var history = new MatchHistory(cards, words);
        int cursor = 0, revision = 0;
        BattlefieldPresentation Publish()
        {
            var sent = events.GetLogSince(cursor).Select(e => e.ProjectFor(viewer)).ToList();
            cursor = events.Count;
            var update = new SeatUpdate(engine.ViewFor(viewer), sent, cursor, null) { SessionId = new(1), Revision = ++revision };
            history.Add(update);
            return projector.Project(update, history.Snapshot());
        }
        var before = Publish();
        var actions = engine.GenerateLegalActions("A");
        engine.PerformAction(name switch
        {
            "evolve" => new EvolvePokemonAction("A", attacker.InstanceId, played!.InstanceId), "evolve-bench" => new EvolvePokemonAction("A", benched.InstanceId, played!.InstanceId),
            _ when played != null => actions.OfType<PlayTrainerAction>().First(a => a.HandCardInstanceId == played.InstanceId),
            _ when name.StartsWith("ability", StringComparison.Ordinal) => actions.OfType<UseAbilityAction>().Last(),
            _ => actions.OfType<AttackAction>().Last(),
        });
        // A Tool asks for its Pokémon.
        if (name == "tool" && engine.State.PendingChoice is { } host) engine.PerformAction(new SubmitChoiceAction("A", ChoiceResponse.ForSelected(host.ContextId, [host.Candidates[0]])));
        // Water Shuriken asks for its target after it is used: a Pokémon on the Bench.
        if (name == "ability-hit") { var asked = engine.State.PendingChoice!; engine.PerformAction(new SubmitChoiceAction("A", ChoiceResponse.ForSelected(asked.ContextId, [asked.Candidates.Single(c => c.Id.EndsWith(second.InstanceId, StringComparison.Ordinal))]))); }
        return new(name, before, Publish());
    }
}
