using System.Collections.Immutable;
using System.Globalization;
using PocketEngine.Client.Core;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;
using static PocketEngine.Tests.InformationAndBoardCardTests;

namespace PocketEngine.Tests;

/// <summary>
/// Nothing hidden by accident (Milestone 6 G2): every event has a Battle Log line or a listed reason to have none, and cards an effect shows reach the players
/// allowed to see them, and nobody else, as a <see cref="RevealPresentation"/> the table keeps on screen until it is closed.
/// </summary>
public static class NothingHiddenTests
{
    private const string HandScope = "P-A:P-A-003", Pokedex = "P-A:P-A-004", GapsPage = "docs/client/architecture/gameplay-gaps.md";
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en"), Spanish = CultureInfo.GetCultureInfo("es");

    /// <summary>An event type nobody has heard of.</summary>
    private sealed record SomethingNew(string PlayerId) : GameEventData;

    private static SeatUpdate Update(World w, string viewer, int from = 0) =>
        new(w.Engine.ViewFor(viewer), [.. w.Events.GetLogFor(viewer).Skip(from)], w.Events.Count, null) { SessionId = new(1), Revision = from + 1 };
    private static EventCuePresentation Seen(World w, string viewer)
    {
        var history = new MatchHistory(TestData.Released, English);
        history.Add(Update(w, viewer));
        return history.Snapshot();
    }

    /// <summary>A table of released cards: p1 holds <paramref name="card"/>, p2 holds Potion and Poké Ball, and p1's deck is Bulbasaur, Ivysaur, Charmander and Squirtle.</summary>
    private static (World World, CardInstance Card) Table(string card)
    {
        var w = W();
        Put(w, "p1", "A1:A1-001", "active"); Put(w, "p2", "A1:A1-001", "active");
        Put(w, "p2", "P-A:P-A-001", "hand"); Put(w, "p2", "P-A:P-A-005", "hand");
        foreach (string key in new[] { "A1:A1-001", "A1:A1-002", "A1:A1-033", "A1:A1-053" }) Put(w, "p1", key, "deck");
        return (w, Put(w, "p1", card, "hand"));
    }

    private static string Name(string key) => TestData.Released.Get(key).Name;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Nothing hidden (M6 G2): the events that leave no line are the ones gameplay-gaps.md lists, with the same reasons", () =>
        {
            string page = File.ReadAllText(Path.Combine(World.RepoRoot(), GapsPage)).ReplaceLineEndings("\n");
            string section = page[page.IndexOf("## Silent on purpose", StringComparison.Ordinal)..]; section = section[..section.IndexOf("\n## ", 3, StringComparison.Ordinal)];
            var rows = section.Split('\n').Where(l => l.StartsWith("| ", StringComparison.Ordinal)).Skip(2).Select(l => l.Trim('|', ' '));
            Check.Seq(MatchHistory.Silent.Select(s => s.Key + " | " + s.Value), rows, "the page and MatchHistory.Silent");
            foreach (var (type, reason) in MatchHistory.Silent)
            {
                var data = EventReader.Types.FirstOrDefault(t => t.Name == type);
                Check.True(data != null && reason.Length > 0, type + " is an event of the engine, with a reason");
                Check.Eq(0, Lines(EventReader.Sample(data!)).Length, type + " is on the list and has a line as well");
            }
        });

        yield return ("Nothing hidden (M6 G2): an event type with neither a line nor a reason is a gap", () =>
        {
            var gap = EventReader.Read(W().Engine.ViewFor("p1"), Log(new SomethingNew("p1"))).Single().Gap;
            Check.Eq(GameplayCoverage.NoLine + ": SomethingNew", gap?.Name ?? "none");
            Check.True(EventReader.Read(W().Engine.ViewFor("p1"), Log(new PhaseChanged("p1", TurnPhase.Action))).Single().Gap == null, "a listed reason is enough");
        });

        yield return ("Nothing hidden (M6 G2): Hand Scope shows the hand to the player who used it; the other player learns only that it was looked at", () =>
        {
            var (w, card) = Table(HandScope);
            PlayTrainer(w, card);
            var looker = Seen(w, "p1");
            var reveal = looker.Reveals.Single();
            Check.Seq(["P-A:P-A-001", "P-A:P-A-005"], reveal.Shown.Select(c => c.DefinitionKey));
            Check.Eq("p2's hand", reveal.Text);
            Check.Eq($"p1 looked at p2's hand: {Name("P-A:P-A-001")}, {Name("P-A:P-A-005")}.", looker.History.Last());
            var owner = Seen(w, "p2");
            Check.Eq(0, owner.Reveals.Length, "nothing is shown to the player whose hand it is");
            Check.Eq("p1 looked at p2's hand of 2 card(s).", owner.History.Last());
        });

        yield return ("Nothing hidden (M6 G2): Pokédex shows the top of the deck, first card first; the other player learns only how many", () =>
        {
            var (w, card) = Table(Pokedex);
            PlayTrainer(w, card);
            Check.Seq(["A1:A1-001", "A1:A1-002", "A1:A1-033"], Seen(w, "p1").Reveals.Single().Shown.Select(c => c.DefinitionKey));
            var other = Seen(w, "p2");
            Check.Eq(0, other.Reveals.Length); Check.Eq("p1 looked at the top 3 card(s) of their deck.", other.History.Last());
            foreach (string key in new[] { "A1:A1-002", "A1:A1-033", "A1:A1-053" })
                Check.False(other.History.Any(line => line.Contains(Name(key), StringComparison.Ordinal)), "the other player's log names " + Name(key));
        });

        yield return ("Nothing hidden (M6 G2): a player a card was hidden from never reads its name, whatever the event", () =>
        {
            // One of each event that hides something, for A. B's log must not name the card, and nothing may be shown to B.
            const string secret = "A1:A1-053";
            var cards = new List<Dictionary<string, string>> { new() { ["instanceId"] = "c-9", ["definitionKey"] = secret } };
            GameEventData[] events =
            [
                CardCreated.Of("p1", "c-9", secret, "rental"), CardDrawn.Of("p1", "c-9"), SearchResolved.Of("p1", ["c-9"]), HandRevealed.Of("p2", "p1", cards),
                DeckLooked.Of("p1", "p1", cards, 1, 0), DeckLooked.Of("p2", "p1", cards, 0, 0),
                new CardsShuffledIntoDeck("p1", 1, cards, "p1", ["cards"]),
            ];
            foreach (var evt in events)
            {
                var (mine, theirs) = (Snapshot("p1", evt), Snapshot("p2", evt));
                string type = evt.EventType();
                if (evt is not (CardDrawn or SearchResolved)) Check.True(mine.History.Single().Contains(Name(secret), StringComparison.Ordinal), type + ": the player who may see the card reads its name");
                Check.False(theirs.History.Single().Contains(Name(secret), StringComparison.Ordinal), type + ": " + theirs.History.Single());
                Check.Eq(0, theirs.Reveals.Length, type);
            }
            // Public ones are shown to both.
            foreach (var evt in new GameEventData[] { CardsRevealed.Of("p1", cards), DeckRevealed.Of("p1", cards) })
                foreach (string viewer in new[] { "p1", "p2" }) Check.Eq(secret, Snapshot(viewer, evt).Reveals.Single().Shown.Single().DefinitionKey, evt.EventType() + " to " + viewer);
        });

        yield return ("Nothing hidden (M6 G2): cards the player has just picked from are not shown a second time, the same cards later are", () =>
        {
            Dictionary<string, string> Card(string id) => new() { ["instanceId"] = id, ["definitionKey"] = "A1:A1-001" };
            ChoicePending Asked(string player, params string[] ids) => new(player, "c", "instance", ids, null, null, null);
            var looked = DeckLooked.Of("p1", "p1", [Card("c-1"), Card("c-2")], 1, 0);
            Check.Eq(0, Snapshot("p1", Asked("p1", "c-2", "c-1"), looked).Reveals.Length, "just picked from");
            Check.Eq(1, Snapshot("p1", Asked("p1", "c-2", "c-1"), looked, looked).Reveals.Length, "looked at again");
            Check.Eq(1, Snapshot("p1", Asked("p1", "c-1", "c-2", "c-3"), looked).Reveals.Length, "the pick was from other cards too: which of them these are is new");
            Check.Eq(1, Snapshot("p1", Asked("p1", "c-1", "c-2"), new TurnStarted("p2", 3, null), looked).Reveals.Length, "a pick of an earlier turn");
        });

        yield return ("Nothing hidden (M6 G2): a reveal stays with the match, its cards and words follow the language, and a fork keeps it", () =>
        {
            var (w, card) = Table(HandScope);
            PlayTrainer(w, card);
            var history = new MatchHistory(TestData.Released, English);
            var update = Update(w, "p1");
            history.Add(update);
            history.Add(new SeatUpdate(w.Engine.ViewFor("p1"), [], w.Events.Count, null) { SessionId = new(1), Revision = 9 });
            var kept = history.Fork().Snapshot();
            Check.Eq(1, kept.Reveals.Length, "after an update with nothing in it, and in a fork");
            var spanish = new BattlefieldProjector(TestData.Released, 3, Spanish).Project(update, MatchHistory.Localize(kept, new(Spanish)));
            var reveal = spanish.Events.Reveals.Single();
            Check.Eq("Mano de p2", reveal.Text);
            Check.Seq(["P-A:P-A-001", "P-A:P-A-005"], reveal.Cards.Select(c => c.DefinitionKey));
            Check.Seq(reveal.Shown.Select(c => new EnglishTextResolver(Spanish).LocalizedName(TestData.Released.Get(c.DefinitionKey).LocalizedName.Values, "")), reveal.Cards.Select(c => c.Face!.Name), "names in Spanish");
        });

        yield return ("Nothing hidden (M6 G2): reveals show one at a time, oldest first, until each is closed, and a match that is opened again shows none of its old ones", () =>
        {
            var w = W();
            BattlefieldPresentation Table(long match, params int[] reveals) => new BattlefieldProjector(TestData.Released, 3, English).Project(Update(w, "p1") with { SessionId = new(match) },
                EventCuePresentation.Empty with { Reveals = [.. reveals.Select(sequence => new RevealPresentation(sequence, "", []))] });
            var ledger = new RevealLedger();
            Check.True(ledger.Next(Table(1)) == null, "a new match has nothing to show");
            Check.Eq(4, ledger.Next(Table(1, 4))!.EventSequence);
            var both = Table(1, 4, 9);
            Check.Eq(4, ledger.Next(both)!.EventSequence, "the open one stays while the match goes on");
            ledger.Close(ledger.Next(both)!);
            Check.Eq(9, ledger.Next(both)!.EventSequence, "then the next");
            ledger.Close(ledger.Next(both)!);
            Check.True(ledger.Next(both) == null, "and none comes back");
            Check.True(ledger.Next(Table(2, 3)) == null, "a prepared match does not open on what it showed before it was saved");
            Check.Eq(5, ledger.Next(Table(2, 3, 5))!.EventSequence, "what it shows from then on does");
        });
    }

    private static IReadOnlyList<GameEvent> Log(GameEventData data, string viewer = "p1")
    {
        var bus = new EventBus(); bus.Emit(data);
        return bus.GetLogFor(viewer);
    }
    private static EventCuePresentation Snapshot(string viewer, params GameEventData[] events)
    {
        var bus = new EventBus();
        foreach (var e in events) bus.Emit(e);
        var history = new MatchHistory(TestData.Released, English);
        history.Add(new SeatUpdate(W().Engine.ViewFor(viewer), bus.GetLogFor(viewer), bus.Count, null) { SessionId = new(1), Revision = 1 });
        return history.Snapshot();
    }
    private static ImmutableArray<string> Lines(GameEventData data) => Snapshot("p1", data).History;
}
