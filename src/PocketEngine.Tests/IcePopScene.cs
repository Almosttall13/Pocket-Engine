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

/// <summary>Lucky Ice Pop played by the real engine on a table made by hand, for the client's motion checks, which link this file: the client itself knows no engine types.</summary>
internal static class IcePopScene
{
    /// <summary>The boards before and after player A plays Lucky Ice Pop on a damaged Pokémon.</summary>
    public static (BattlefieldPresentation Before, BattlefieldPresentation After, string Card) Play(CardDatabase cards, Ruleset rules, string viewer, bool heads, SessionId match)
    {
        const string Pop = "B2:B2-145", Pikachu = "A1:A1-094", Bulbasaur = "A1:A1-001";
        var words = CultureInfo.GetCultureInfo("en");
        // The first seed whose coin lands that way.
        for (int seed = 1; seed <= 40; seed++)
        {
            var events = new EventBus();
            var engine = new RulesEngine(rules, cards, events, new Rng(seed)) { AllowScenarios = true };
            List<DeckListEntry> deck = [new(Bulbasaur, 20)];
            engine.StartGameState("ice-pop", [new("A", ["grass"], deck), new("B", ["fire"], deck)], 3, DeckRules.Scenario);
            int made = 0;
            CardInstance Made(string player, string key) { var c = CardInstance.Restore("r-" + (++made).ToString(CultureInfo.InvariantCulture), key, player); c.TurnPlayed = 1; return c; }
            foreach (string player in new[] { "A", "B" })
            {
                var p = engine.State.Player(player);
                p.Hand.Clear(); p.Deck.Clear(); p.Discard.Clear(); p.Bench.Clear(); p.SetupReady = true; p.TurnsTaken = 3;
                p.Active = Made(player, Pikachu); p.Active.Damage = 30;
                for (int i = 0; i < 5; i++) p.Deck.Add(Made(player, Bulbasaur));
                p.Hand.Add(Made(player, Bulbasaur)); p.Hand.Add(Made(player, Pikachu));
            }
            var pop = Made("A", Pop); engine.State.Player("A").Hand.Insert(1, pop);
            var s = engine.State; s.Status = GameStatus.InProgress; s.Phase = TurnPhase.Action; s.TurnNumber = 7; s.ActivePlayerId = "A";
            engine.RebaselineInvariants();

            var projector = new BattlefieldProjector(cards, rules, words); var history = new MatchHistory(cards, words); int cursor = 0, revision = 0;
            BattlefieldPresentation Publish()
            {
                var sent = events.GetLogSince(cursor).Select(e => e.ProjectFor(viewer)).ToList(); cursor = events.Count;
                var update = new SeatUpdate(engine.ViewFor(viewer), sent, cursor, null) { SessionId = match, Revision = ++revision };
                history.Add(update);
                return projector.Project(update, history.Snapshot());
            }
            var before = Publish();
            engine.PerformAction(new PlayTrainerAction("A", pop.InstanceId));
            if (engine.State.PendingChoice != null) throw new InvalidOperationException("Lucky Ice Pop asks something.");
            if (engine.State.Player("A").Hand.Any(c => c.InstanceId == pop.InstanceId) == heads) return (before, Publish(), pop.InstanceId);
        }
        throw new InvalidOperationException("No seed gives the coin that is wanted.");
    }
}
