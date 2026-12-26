using System.Collections.Immutable;
using PocketEngine.App;
using PocketEngine.Client.Core;
using PocketEngine.Engine;

namespace PocketEngine.Tests;

/// <summary>The player's own decks on the device (Milestone 8 B2): files, damage, and what a session offers.</summary>
public static class SavedDeckTests
{
    private static ClientSession Launch() => new(ClientCoreTests.Catalog(), nextSeed: () => 1) { AiPacing = TimeSpan.Zero, DeckFiles = SavedDeckFiles.OnDevice() };
    private static DeckOption Saved(ClientSession session, string id) => session.Decks.Single(d => d.Id == id);
    private static string Code(ClientSession session, string id) => string.Join(",", Saved(session, id).Problems[session.DefaultRulesetId].Select(p => p.Code));

    private static void Same(DeckContents expected, DeckContents? actual, string what)
    {
        Check.Eq(expected.Name, actual?.Name ?? "(none)", what);
        Check.Seq(expected.EnergyTypes, actual!.EnergyTypes, what);
        Check.Seq(expected.Cards, actual.Cards, what);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Saved decks (M8 B2): every built-in deck can be copied, and the copies are the same after a restart", () => OnHost(_ =>
        {
            var first = Launch();
            var copies = first.Decks.Select(d => (first.DeckContents(d.Id)!, first.SaveDeck(first.DeckContents(d.Id)!)!.Id)).ToList();
            Check.Eq(copies.Count, copies.Select(c => c.Id).Distinct().Count(), "every copy has its own id");
            var next = Launch();
            foreach (var (contents, id) in copies)
            {
                Same(contents, next.DeckContents(id), id);
                Check.True(Saved(next, id) is { IsSaved: true } deck && deck.IsPlayableUnder(next.DefaultRulesetId), id);
            }
        }));

        yield return ("Saved decks (M8 B2): a deck is listed first and at once when saved, changed or deleted, finished or not; built-in decks cannot be changed", () => OnHost(folder =>
        {
            var session = Launch();
            var builtIn = session.Decks;
            Check.True(builtIn.Length > 0 && !builtIn.Any(d => d.IsSaved));
            var contents = session.DeckContents("pikachu-ex")! with { Name = " Pokémon: Fire/Fury? " };
            string id = session.SaveDeck(contents)!.Id;
            Check.Eq("my-pok-mon-fire-fury", id);
            Check.Eq("my-pok-mon-fire-fury-2", session.SaveDeck(contents)!.Id, "a second of the same name");
            Check.Eq("my-deck", session.SaveDeck(new("鳳王", [], []))!.Id, "a name without plain letters");
            Check.Eq(3, session.Decks.TakeWhile(d => d.IsSaved).Count(), "the player's come first");
            Check.Eq(builtIn.Length + 3, session.Decks.Length);
            Check.Eq("INVALID_DECK_ENERGY_TYPES,INVALID_DECK_SIZE,NO_BASIC_IN_DECK", Code(session, "my-deck"), "an empty deck says all that is missing");

            var changed = contents with { Name = "Renamed", Cards = contents.Cards.RemoveAt(0) };
            Check.Eq("Renamed", session.SaveDeck(changed, id)!.DisplayName);
            Check.Eq("INVALID_DECK_SIZE", Code(session, id));
            Same(changed, Launch().DeckContents(id), "the change after a restart");
            Check.True(session.DeleteDeck(id) && !session.DeleteDeck(id) && !session.DeleteDeck("pikachu-ex"));
            Check.False(session.Decks.Concat(Launch().Decks).Any(d => d.Id == id), "deleted, also after a restart");
            Check.Throws<ArgumentException>(() => session.SaveDeck(contents, "pikachu-ex"));
            Check.Throws<ArgumentException>(() => session.SaveDeck(contents, id));
            Check.Eq(2, Directory.GetFiles(Path.Combine(folder, "my-decks")).Length, "nothing else is left behind");

            var memory = new ClientSession(ClientCoreTests.Catalog());
            memory.SaveDeck(contents);
            Check.Eq(builtIn.Length + 1, memory.Decks.Length);
            Check.Eq(2, Directory.GetFiles(Path.Combine(folder, "my-decks")).Length, "a session that was not given the device writes nothing");
        }));

        yield return ("Saved decks (M8 B2): a damaged file affects only its own deck, which is listed and can be deleted", () => OnHost(folder =>
        {
            var session = Launch();
            var contents = session.DeckContents("pikachu-ex")! with { Name = "Whole" };
            string id = session.SaveDeck(contents)!.Id, decks = Path.Combine(folder, "my-decks"), whole = File.ReadAllText(Path.Combine(decks, id + ".json"));
            string[] damage = ["", "null", "[]", "{ not json", "\0\0\0", whole[..(whole.Length / 2)], """{ "cards": null }""", """{ "cards": [null] }""", """{ "energyTypes": [null] }""", """{ "energyTypes": null }""",
                """{ "cards": [ { "set": "A1", "name": "Pikachu", "count": 2147483647 }, { "set": "A1", "name": "Pikachu", "count": 2147483647 } ] }""", """{ "cards": [ { "set": null, "name": null, "id": null } ] }"""];
            for (int i = 0; i < damage.Length; i++) File.WriteAllText(Path.Combine(decks, "damaged-" + i + ".json"), damage[i]);
            var next = Launch();
            for (int i = 0; i < damage.Length; i++)
            {
                string code = Code(next, "damaged-" + i);
                Check.True(code is "DECK_UNREADABLE" or "DECK_UNRESOLVED", damage[i] + ": " + code);
            }
            Same(contents, next.DeckContents(id), "the whole deck");
            Check.True(Saved(next, id).IsPlayableUnder(next.DefaultRulesetId));
            Check.Throws<ArgumentException>(() => next.SaveDeck(contents, "damaged-3"));
            Check.True(next.DeleteDeck("damaged-3") && !File.Exists(Path.Combine(decks, "damaged-3.json")));
        }));

        yield return ("Saved decks (M8 B2): an app killed while saving leaves the old file whole, and a save that fails changes nothing", () => OnHost(folder =>
        {
            var session = Launch();
            var contents = session.DeckContents("pikachu-ex")! with { Name = "Kept" };
            string id = session.SaveDeck(contents)!.Id, half = Path.Combine(folder, "my-decks", id + ".json.new");
            File.WriteAllText(half, "{ \"displayName\": \"Ha");
            var next = Launch();
            Same(contents, next.DeckContents(id), "the old deck");
            Check.Eq(1, next.Decks.Count(d => d.IsSaved), "the half-written file is no deck");
            Check.Eq("Again", next.SaveDeck(contents with { Name = "Again" }, id)!.DisplayName, "and does not stop the next save");

            // A folder in its place: the text cannot be written.
            Directory.CreateDirectory(half);
            Check.True(next.SaveDeck(contents with { Name = "Lost" }, id) == null);
            Check.Eq("Again", Saved(next, id).DisplayName); Check.Eq("Again", Saved(Launch(), id).DisplayName);
        }));

        yield return ("Saved decks (M8 B2): a card that no longer exists is named and kept, and a card whose name was corrected is found by its id", () => OnHost(folder =>
        {
            var session = Launch();
            var contents = session.DeckContents("pikachu-ex")!;
            var gone = contents with { Name = "Gone", Cards = contents.Cards.SetItem(0, new("ZZ:ZZ-001", "Card Of Tomorrow", 2, Known: false)) };
            string id = session.SaveDeck(gone)!.Id;
            var next = Launch();
            Check.Eq("DECK_UNRESOLVED", Code(next, id));
            Check.Eq("Card Of Tomorrow", Saved(next, id).Problems[next.DefaultRulesetId].Single().Cards);
            next.SaveDeck(next.DeckContents(id)!, id);
            Same(gone, Launch().DeckContents(id), "saved again, the card is still in it");

            string kept = session.SaveDeck(contents with { Name = "Old name" })!.Id, file = Path.Combine(folder, "my-decks", kept + ".json");
            string name = contents.Cards[0].Name, text = File.ReadAllText(file);
            Check.True(text.Contains($"\"{name}\"", StringComparison.Ordinal));
            File.WriteAllText(file, text.Replace($"\"{name}\"", "\"Pikachoo\"", StringComparison.Ordinal));
            Check.True(Saved(Launch(), kept).IsPlayableUnder(session.DefaultRulesetId));
            Check.Eq(name, Launch().DeckContents(kept)!.Cards[0].Name);
        }));

        yield return ("Saved decks (M8 B2): a match is dealt from a saved deck, keeps its name when the deck is deleted, and cannot be played again then", () => InScratchFolder(_ =>
            PlayAsync().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult()));
    }

    private static async Task PlayAsync()
    {
        using var host = new ClientCoreTests.SingleThreadHost();
        var session = await host.On(Launch);
        await host.On(session.AttachSurface);
        string mine = session.SaveDeck(session.DeckContents("pikachu-ex")! with { Name = "Mine" })!.Id;
        string unfinished = session.SaveDeck(new("Unfinished", ["fire"], []))!.Id;
        bool refused = false;
        try { await session.StartNewMatchAsync(unfinished, mine); } catch (ArgumentException) { refused = true; }
        Check.True(refused && !session.Started, "an unfinished deck starts no match");
        await session.StartNewMatchAsync(mine, "honey-gather");
        Check.True(session.Started && session.CanPlayAgain);
        session.DeleteDeck(mine);
        Check.False(session.CanPlayAgain);
        await session.ConcedeAsync();
        Check.Eq("Mine", session.History.Load().Single().Summary.You.Deck!);
        await session.CloseAsync();
    }

    /// <summary>In a scratch folder, on a thread like the UI's: a session is made on one.</summary>
    private static void OnHost(Action<string> check) => InScratchFolder(folder =>
    {
        using var host = new ClientCoreTests.SingleThreadHost();
        host.On(() => { check(folder); return 0; }).WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
    });

    private static void InScratchFolder(Action<string> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "pocket-decks-" + Guid.NewGuid().ToString("N"));
        string? previous = ClientStorage.Folder;
        ClientStorage.Folder = folder;
        try { check(folder); }
        finally
        {
            ClientStorage.Folder = previous;
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
