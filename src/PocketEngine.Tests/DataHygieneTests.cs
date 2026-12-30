using System.Text.Json;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>The card files and deck lists agree with themselves: a card's file name, its id and its set say the same thing, and a deck entry names exactly one card.</summary>
public static class DataHygieneTests
{
    private static IEnumerable<(string File, string SetId, string Id)> AllCardFiles()
    {
        var root = Path.Combine(World.RepoRoot(), "data", "cards");
        foreach (var f in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f));
            var setId = doc.RootElement.GetProperty("setId").GetString()!;
            foreach (var c in doc.RootElement.GetProperty("cards").EnumerateArray()) yield return (Path.GetRelativePath(root, f), setId, c.GetProperty("id").GetString()!);
        }
    }

    private static CardDatabase Db(params (string Set, string Id, string Name)[] cards)
    {
        var db = new CardDatabase();
        foreach (var (set, id, name) in cards)
            db.LoadSet(new CardSetFile { SetId = set, SetVersion = 1, Cards = new() { new CardDefinition { Id = id, Name = name, CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 60, Stage = PokemonStage.Basic, Types = new() { "water" } } } } });
        return db;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("data: every card's id starts with its file's set id, and its file name starts with the id (set, id and file name agree)", () =>
        {
            var bad = new List<string>();
            foreach (var (file, setId, id) in AllCardFiles())
            {
                var stem = Path.GetFileNameWithoutExtension(file);
                if (!id.StartsWith(setId + "-", StringComparison.Ordinal)) bad.Add($"{file}: id {id} does not belong to set {setId}");
                if (!stem.StartsWith(id.ToLowerInvariant() + "-", StringComparison.Ordinal)) bad.Add($"{file}: the file name does not start with the id {id}");
            }
            Check.True(bad.Count == 0, string.Join("; ", bad));
        });

        yield return ("data: a set id is the set's code (A1, A1a, B2A, C1, P-A, P-C, SP1), never a project nickname", () =>
        {
            var sets = AllCardFiles().Select(c => c.SetId).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
            var bad = sets.Where(s => !System.Text.RegularExpressions.Regex.IsMatch(s, "^(P-[ABC]|SP1|[ABC][0-9]+[a-zA-Z]*)$")).ToList();
            Check.True(bad.Count == 0, "unexpected set ids: " + string.Join(", ", bad));
        });

        yield return ("data: every deck list resolves, each entry to exactly one card", () =>
        {
            foreach (var f in Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json"))
                Check.True(DeckList.LoadFromFile(f).Resolve(TestData.All).Count > 0, f);
        });

        yield return ("decks: a name that fits several prints is refused with their ids; an entry's `id` picks exactly one", () =>
        {
            var db = Db(("A1", "A1-206", "Eevee"), ("A1", "A1-207", "Eevee"), ("A1", "A1-208", "Eevee"), ("A1", "A1-001", "Bulbasaur"));
            var ambiguous = new DeckList { DeckId = "d", Cards = new() { new() { Set = "A1", Name = "Eevee", Count = 2 } } };
            var ex = Check.Throws<InvalidOperationException>(() => ambiguous.Resolve(db));
            Check.True(ex.Message.Contains("A1-206") && ex.Message.Contains("A1-207") && ex.Message.Contains("A1-208") && ex.Message.Contains("ambiguous"), ex.Message);
            var chosen = new DeckList { DeckId = "d", Cards = new() { new() { Set = "A1", Name = "Eevee", Id = "A1-207", Count = 2 }, new() { Set = "A1", Name = "Bulbasaur", Count = 1 } } }.Resolve(db);
            Check.Seq(new[] { "A1:A1-207", "A1:A1-001" }, chosen.Select(e => e.Key));
            var unknown = new DeckList { DeckId = "d", Cards = new() { new() { Set = "A1", Name = "Eevee", Id = "A1-999" } } };
            Check.True(Check.Throws<InvalidOperationException>(() => unknown.Resolve(db)).Message.Contains("unknown card"), "an id that matches nothing is unknown, not ambiguous");
        });
    }
}
