using System.Collections.Immutable;
using PocketEngine.App;
using PocketEngine.Client.Core;

namespace PocketEngine.Tests;

/// <summary>Deck codes (Milestone 8 B5): their text, and which cards their numbers are. That a picture of one reads, the smoke harness checks.</summary>
public static class DeckCodeTests
{
    // What the phone read from deck-code-1.svg in the camera trial.
    private const string Shared = "CpiWqJiWqJidTJidTJidVpidVpiWnpiWnpiWxpiWxgoAV6gAV6gAV7IAV7IAWAwAWAwAWBYAWBYAV+QAV+4BBg==";

    private static readonly Lazy<(PreparedMatchCatalog Catalog, DeckCodeCards Codes)> Released = new(() =>
    {
        string data = Path.Combine(World.RepoRoot(), "data");
        var catalog = PreparedMatchCatalog.Load(TestData.ReleasedCardFiles().Select(File.ReadAllText),
            Directory.GetFiles(Path.Combine(data, "rulesets"), "*.json").Order(StringComparer.Ordinal).Select(File.ReadAllText), "pocket-v4", new Dictionary<string, string>(),
            decks: Directory.GetFiles(Path.Combine(data, "decks"), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f), File.ReadAllText));
        return (catalog, new DeckCodeCards(File.ReadAllText(Path.Combine(World.RepoRoot(), "tools/deck-codes/card-map.json")), catalog));
    });

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Deck codes (M8 B5): a code shared by the game reads, and is written again letter for letter", () =>
        {
            var code = DeckCode.Parse(Shared)!;
            Check.Eq(10, code.Trainers.Count); Check.Eq(10, code.Pokemon.Count);
            Check.Eq(Shared, code.ToText());
            var deck = Released.Value.Codes.Read(code, "Scanned");
            Check.True(deck.Name == "Scanned" && deck.EnergyTypes.SequenceEqual(["fighting"]) && deck.Cards.Sum(c => c.Count) == 20 && deck.Cards.All(c => c.Known));
            Check.True(new[] { "Diglett", "Dugtrio", "Whiscash" }.All(name => deck.Cards.Any(c => c.Name == name)), string.Join(", ", deck.Cards.Select(c => c.Name)));
            Check.Eq(Shared, Released.Value.Codes.Write(deck)!.ToText());
        });

        yield return ("Deck codes (M8 B5): every built-in deck survives its code: the same cards by name, copies and Energy, and still playable", () =>
        {
            var (catalog, codes) = Released.Value;
            Check.True(catalog.Decks.Length >= 30, "the built-in decks were loaded");
            foreach (var option in catalog.Decks)
            {
                var deck = catalog.ContentsOf(option.Id)!;
                var text = codes.Write(deck)?.ToText();
                Check.True(text != null, option.Id + " has no code");
                var back = codes.Read(DeckCode.Parse(text!)!, deck.Name);
                Check.True(back.EnergyTypes.SequenceEqual(deck.EnergyTypes), option.Id + ": Energy");
                Check.Eq(Lines(deck), Lines(back));
                Check.True(catalog.CheckDeck(back).IsPlayableUnder("pocket-v4"), option.Id + " cannot be played after its code");
            }
        });

        yield return ("Deck codes (M8 B5): every released card has a number, which reads as a card of the same name", () =>
        {
            var (catalog, codes) = Released.Value;
            foreach (string key in catalog.CardKeys)
            {
                var card = catalog.DeckCard(key);
                var code = codes.Write(new("One card", ["fire"], [card with { Count = 20 }]));
                Check.True(code != null, key + " has no number");
                Check.True(codes.Read(code!, "").Cards.Single() is { Known: true, Count: 20 } read && read.Name == card.Name, key);
            }
        });

        yield return ("Deck codes (M8 B5): a card this version does not have is kept by its number and named, and the rest of the deck stays", () =>
        {
            var (catalog, codes) = Released.Value;
            var code = DeckCode.Parse(Shared)!;
            var deck = codes.Read(code with { Pokemon = [9_999_990, 9_999_990, .. code.Pokemon.Skip(2)] }, "Newer");
            Check.True(deck.Cards.Single(c => !c.Known) is { Name: "#9999990", Count: 2 } && deck.Cards.Where(c => c.Known).Sum(c => c.Count) == 18);
            // Through the file it is saved in, too.
            var saved = catalog.ReadSavedDeck("newer", catalog.WriteSavedDeck("newer", deck));
            Check.True(saved.Option.Problems["pocket-v4"].Any(p => p.Code == "DECK_UNRESOLVED" && p.Cards.Contains("#9999990", StringComparison.Ordinal)));
            Check.Eq(Lines(deck), Lines(saved.Contents!));
        });

        yield return ("Deck codes (M8 B5): a deck with an Energy number that is not known is refused, not read without that Energy", () =>
        {
            // The sample ends with its Energy: how many types, then their numbers.
            var cards = Convert.FromBase64String(Shared)[..^2];
            string With(params byte[] energy) => Convert.ToBase64String([.. cards, (byte)energy.Length, .. energy]);
            foreach (byte unknown in (byte[])[0, 9, 12, 255])
            {
                Check.True(DeckCode.Parse(With(unknown)) == null, unknown + " alone is read");
                Check.True(DeckCode.Parse(With(6, unknown)) == null, unknown + " beside a known one is read");
            }
            var (_, codes) = Released.Value;
            foreach (var (number, type) in DeckCode.EnergyNames)
                Check.Seq([type], codes.Read(DeckCode.Parse(With((byte)number))!, "Deck").EnergyTypes);
            Check.Eq(0, DeckCode.Parse(With())!.Energy.Count, "a code may leave the Energy out");
        });

        yield return ("Deck codes (M8 B5): text that is no deck is refused, and a deck no code can hold has none", () =>
        {
            var bytes = Convert.FromBase64String(Shared);
            string[] wrong = ["", "https://example.com", "hello", Shared[..^4], Shared + "AAAA", Convert.ToBase64String([.. bytes[..^2], 4, 1, 2, 3, 4]), Convert.ToBase64String([.. bytes[..^2], 2, 6, 6]), Convert.ToBase64String([255, .. bytes[1..]])];
            foreach (string text in wrong) Check.True(DeckCode.Parse(text) == null, "'" + text + "' reads as a deck");
            var (_, codes) = Released.Value;
            var deck = codes.Read(DeckCode.Parse(Shared)!, "Deck");
            Check.True(codes.Write(deck with { EnergyTypes = [] })?.Energy.Count == 0, "a code may leave the Energy out");
            Check.True(codes.Write(deck with { Cards = deck.Cards.RemoveAt(0) }) == null, "too few cards");
            Check.True(codes.Write(deck with { EnergyTypes = ["fire", "water", "grass", "metal"] }) == null, "four Energy types");
            Check.True(codes.Write(deck with { Cards = deck.Cards.SetItem(0, new DeckCard("ZZ:1", "Unknown", deck.Cards[0].Count, Known: false)) }) == null, "an unknown card");
        });
    }

    private static string Lines(DeckContents deck) => string.Join("; ", deck.Cards.GroupBy(c => c.Name).Select(c => c.Key + " x" + c.Sum(x => x.Count)).Order(StringComparer.Ordinal));
}
