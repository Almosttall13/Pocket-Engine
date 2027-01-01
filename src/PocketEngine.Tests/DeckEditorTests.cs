using System.Collections.Immutable;
using System.Globalization;
using PocketEngine.App;
using PocketEngine.Client.Core;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>The deck editor (Milestone 8 B4): what it adds, takes out and saves, and that it says of a deck what the engine says.</summary>
public static class DeckEditorTests
{
    private static readonly DeckContents Empty = new("New deck", [], []);
    private static readonly Lazy<CardDatabase> Cards = new(() => TestData.Released);
    private static readonly Lazy<PreparedMatchCatalog> Released = new(() => PreparedMatchCatalog.Load(TestData.ReleasedCardFiles().Select(File.ReadAllText),
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data/rulesets"), "*.json").Order(StringComparer.Ordinal).Select(File.ReadAllText), "pocket-v4", new Dictionary<string, string>()));
    private static ClientSession Session() => new(Released.Value, nextSeed: () => 1) { AiPacing = TimeSpan.Zero };
    private static DeckEditor Editor(ClientSession session, DeckContents? contents = null, string? id = null) => new(session, session.DefaultRulesetId, contents ?? Empty, id);
    private static string Key(string name) => Cards.Value.FindByName(name).OrderBy(c => c.Key, StringComparer.Ordinal).First().Key;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Deck editor (M8 B4): every released card can be added to a deck, up to the ruleset's copies", () => OnHost(() =>
        {
            var session = Session();
            foreach (var card in Released.Value.LibraryAsync(CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult())
            {
                var editor = Editor(session);
                for (int copy = 1; copy <= editor.Limits.MaxCopies; copy++) Check.True(editor.Add(card.Key) == CardAdded.Yes && editor.Copies(card.Key) == copy, card.Key);
                Check.True(editor.Add(card.Key) == CardAdded.NoMoreCopies && editor.Count == editor.Limits.MaxCopies, card.Key + ": one too many");
            }
        }));

        yield return ("Deck editor (M8 B4): after every change the editor, the deck list and ValidateDeck agree on what is wrong", () => OnHost(() =>
        {
            var random = new Random(2026);
            var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v4.json"));
            string[] keys = [.. Cards.Value.All().Select(c => c.Key).Order(StringComparer.Ordinal)];
            string[] basics = [.. keys.Where(k => Cards.Value.Get(k).Pokemon?.Stage == PokemonStage.Basic)];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int playable = 0, refused = 0;
            for (int deck = 0; deck < 40; deck++)
            {
                var session = Session();
                var editor = Editor(session);
                // Few different cards, so that copies run out, and in every other deck no Basic.
                string[] pool = [.. Enumerable.Range(0, 14).Select(_ => deck % 2 == 0 ? basics[random.Next(basics.Length)] : keys[random.Next(keys.Length)])];
                for (int step = 0; step < 60; step++)
                {
                    int what = random.Next(12);
                    if (what == 0) editor.ToggleEnergy(editor.Limits.EnergyTypes[random.Next(editor.Limits.EnergyTypes.Length)]);
                    else if (what == 1 && editor.Contents.Cards.Length > 0) Check.True(editor.Remove(editor.Contents.Cards[random.Next(editor.Contents.Cards.Length)].Key));
                    else if (editor.Add(pool[random.Next(pool.Length)]) != CardAdded.Yes) refused++;
                    var expected = SetupValidator.ValidateDeck(rules, Cards.Value, new PlayerSetup("p1", [.. editor.Contents.EnergyTypes], [.. editor.Contents.Cards.Select(c => new DeckListEntry(c.Key, c.Count))]));
                    Check.Seq(expected.Select(p => p.Code), editor.Problems.Select(p => p.Code), "the editor");
                    seen.UnionWith(expected.Select(p => p.Code));
                    if (editor.Id != null) Check.Seq(expected.Select(p => p.Code), session.Decks.Single(d => d.Id == editor.Id).Problems["pocket-v4"].Select(p => p.Code), "the list");
                    Check.True(editor.Count <= rules.Deck.Size && !expected.Any(p => p.Code == "TOO_MANY_COPIES"), "the editor lets no deck grow past the rules");
                }
                if (editor.Problems.IsEmpty) playable++;
            }
            Check.True(playable > 0 && refused > 0, $"{playable} of the decks are playable and {refused} cards were refused");
            Check.Seq(["INVALID_DECK_ENERGY_TYPES", "INVALID_DECK_SIZE", "NO_BASIC_IN_DECK"], seen.Order(StringComparer.Ordinal));
        }));

        yield return ("Deck editor (M8 B4): each change is saved at once, a new deck has no file before its first, and a full deck takes no more", () => OnHost(() =>
        {
            var session = Session();
            var editor = Editor(session);
            Check.True(editor.Id == null && !session.Decks.Any(d => d.IsSaved), "nothing changed, nothing saved");
            string pikachu = Key("Pikachu");
            Check.False(editor.Remove(pikachu));
            editor.Rename("   "); Check.True(editor.Id == null, "an empty name is no change");
            Check.Eq(CardAdded.Yes, editor.Add(pikachu));
            string id = editor.Id!;
            Check.Eq(1, session.DeckContents(id)!.Cards.Single().Count);
            editor.Rename(" Sparks "); Check.Eq("Sparks", session.Decks.Single(d => d.Id == id).DisplayName);
            foreach (string type in new[] { "lightning", "fire", "water" }) Check.True(editor.ToggleEnergy(type));
            Check.False(editor.ToggleEnergy("grass"), "a fourth Energy type");
            Check.True(editor.ToggleEnergy("fire") && editor.TakesEnergy); Check.Seq(["lightning", "water"], session.DeckContents(id)!.EnergyTypes);
            Check.True(editor.Remove(pikachu)); Check.Eq(0, session.DeckContents(id)!.Cards.Length);
            Check.Eq(1, session.Decks.Count(d => d.IsSaved), "one deck all along");

            var full = Editor(session, session.DeckContents(id)! with { Cards = [.. Cards.Value.All().Where(c => c.Pokemon?.Stage == PokemonStage.Basic).DistinctBy(c => c.Name).OrderBy(c => c.Key, StringComparer.Ordinal).Take(10).Select(c => new DeckCard(c.Key, c.Name, 2))] });
            Check.True(full.Problems.IsEmpty && full.Count == 20);
            Check.Eq(CardAdded.DeckFull, full.Add(Key("Rare Candy")));
        }));

        yield return ("Deck editor (M8 B4): a third copy is refused across prints, and beside a card this version does not have", () => OnHost(() =>
        {
            var prints = Cards.Value.FindByName("Rare Candy").Select(c => c.Key).Order(StringComparer.Ordinal).ToArray();
            Check.True(prints.Length > 1);
            var editor = Editor(Session(), Empty with { Cards = [new("ZZ:ZZ-001", "Card Of Tomorrow", 1, Known: false)] });
            Check.True(editor.Add(prints[0]) == CardAdded.Yes && editor.Add(prints[1]) == CardAdded.Yes);
            Check.Eq(CardAdded.NoMoreCopies, editor.Add(prints[1]));
            Check.Eq("DECK_UNRESOLVED", editor.Problems.Single().Code);
            Check.True(editor.Remove("ZZ:ZZ-001"), "the unknown card can be taken out");
            Check.False(editor.Problems.Any(p => p.Code == "DECK_UNRESOLVED"));
        }));

        yield return ("Deck editor: a deck that holds a reprint keeps it, and the listed printing counts it, adds to it and takes it out", () => OnHost(() =>
        {
            var codes = new DeckCodeCards(File.ReadAllText(Path.Combine(World.RepoRoot(), "tools/deck-codes/card-map.json")), Released.Value);
            var prints = Cards.Value.FindByName("Rare Candy").Select(c => c.Key).ToArray();
            string listed = codes.Listed(prints[0]);
            string[] reprints = [.. prints.Where(p => p != listed)];
            Check.True(reprints.Length > 0 && reprints.All(p => codes.Listed(p) == listed));
            var session = Session();
            DeckEditor With(params DeckCard[] cards) => new(session, session.DefaultRulesetId, Empty with { Cards = [.. cards] }, listed: codes.Listed);
            var editor = With(new DeckCard(reprints[0], "Rare Candy", 1));
            Check.True(editor.Copies(listed) == 1 && editor.Held(listed) == reprints[0]);
            Check.Eq(CardAdded.Yes, editor.Add(listed));
            Check.True(editor.Contents.Cards.Single() is { Count: 2 } line && line.Key == reprints[0], "the copy went to the printing the deck has");
            Check.Eq(CardAdded.NoMoreCopies, editor.Add(listed));
            Check.True(editor.Remove(listed) && editor.Remove(listed) && !editor.Remove(listed) && editor.Contents.Cards.IsEmpty && editor.Held(listed) == null);
            Check.Eq(CardAdded.Yes, editor.Add(listed)); Check.Eq(listed, editor.Contents.Cards.Single().Key);
            // Both printings in one deck: each is changed by its own key.
            var both = With(new DeckCard(reprints[0], "Rare Candy", 1), new DeckCard(listed, "Rare Candy", 1));
            Check.True(both.Copies(listed) == 2 && both.Copies(reprints[0]) == 2 && both.Remove(listed) && both.Contents.Cards.Single().Key == reprints[0]);
        }));

        yield return ("Deck editor (M8 B4): an evolution with nothing to evolve from is a warning that stops no match", () => OnHost(() =>
        {
            var editor = Editor(Session());
            string Warned() => string.Join(",", editor.Option.Warnings.Select(w => w.Code == "NOTHING_TO_EVOLVE_FROM" ? w.Cards : w.Code));
            void Add(string name) => Check.Eq(CardAdded.Yes, editor.Add(Key(name)), name);
            Add("Charizard"); Check.Eq("Charizard", Warned());
            Add("Charmander"); Check.Eq("Charizard", Warned(), "a Basic alone does not bridge the Stage 1");
            Add("Rare Candy"); Check.Eq("", Warned(), "Rare Candy does");
            editor.Remove(Key("Charmander")); Check.Eq("Charizard", Warned(), "but needs the Basic");
            editor.Remove(Key("Rare Candy"));
            Add("Charmeleon"); Check.Eq("Charmeleon", Warned(), "the Stage 2 has its Stage 1, which has nothing");
            Add("Charmander"); Check.Eq("", Warned());
            Check.Eq("Caramelo Raro", Released.Value.CardName(Key("Rare Candy"), CultureInfo.GetCultureInfo("es")));
            var fossil = Cards.Value.All().First(c => c.Pokemon?.EvolvesFrom == "Helix Fossil");
            Add(fossil.Name); Check.Eq(fossil.Name, Warned());
            Add("Helix Fossil"); Check.Eq("", Warned(), "a Fossil is a card to evolve from");
        }));

        yield return ("Deck editor (M8 B4): a deck built by hand starts a match, and a change that cannot be written is kept and written with the next", () => Build().WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult());
    }

    private static async Task Build()
    {
        string folder = Path.Combine(Path.GetTempPath(), "pocket-editor-" + Guid.NewGuid().ToString("N"));
        string? previous = ClientStorage.Folder;
        ClientStorage.Folder = folder;
        try
        {
            using var host = new ClientCoreTests.SingleThreadHost();
            var session = await host.On(() => new ClientSession(Released.Value, nextSeed: () => 1) { AiPacing = TimeSpan.Zero, DeckFiles = SavedDeckFiles.OnDevice() });
            await host.On(session.AttachSurface);
            var editor = Editor(session);
            foreach (string name in new[] { "Pikachu", "Raichu", "Voltorb", "Electrode", "Poké Ball", "Potion", "Professor's Research", "Giovanni", "Sabrina", "Erika" })
                for (int i = 0; i < 2; i++) Check.Eq(CardAdded.Yes, editor.Add(Key(name)), name);
            Check.False(editor.Problems.IsEmpty, "no Energy yet");
            editor.ToggleEnergy("lightning");
            Check.True(editor.Problems.IsEmpty && editor.Option.Warnings.IsEmpty);

            string half = Path.Combine(folder, "my-decks", editor.Id + ".json.new");
            Directory.CreateDirectory(half); // the text cannot be written
            editor.Rename("Lost?");
            Check.True(editor.SaveFailed && editor.Contents.Name == "Lost?" && session.DeckContents(editor.Id!)!.Name == "New deck");
            Directory.Delete(half);
            editor.ToggleEnergy("water");
            Check.True(!editor.SaveFailed && session.DeckContents(editor.Id!) is { Name: "Lost?", EnergyTypes.Length: 2 });

            await session.StartNewMatchAsync(editor.Id!, editor.Id!);
            Check.True(session.Started);
            await session.CloseAsync();
        }
        finally { ClientStorage.Folder = previous; try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static void OnHost(Action check)
    {
        using var host = new ClientCoreTests.SingleThreadHost();
        host.On(() => { check(); return 0; }).WaitAsync(TimeSpan.FromSeconds(120)).GetAwaiter().GetResult();
    }
}
