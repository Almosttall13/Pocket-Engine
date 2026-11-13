using System.Diagnostics;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            string data = FindData();
            var cards = LoadCards(data);
            var ruleset = Ruleset.LoadFromFile(Path.Combine(data, "rulesets", "pocket-v2.json"));
            var decks = Directory.GetFiles(Path.Combine(data, "decks"), "*.json")
                .OrderBy(path => path, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToArray();
            if (decks.Length == 0) throw new InvalidOperationException("No decks were found in data/decks.");
            using var artwork = new LocalCardArtwork(Path.Combine(data, "images"));
            Application.Run(new MatchForm(cards, ruleset, decks, artwork: artwork));
        }
        catch (Exception error)
        {
            Trace.TraceError("Pocket Engine startup failed: {0}", error);
            MessageBox.Show(error.Message, "Pocket Engine", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static CardDatabase LoadCards(string data)
    {
        string directory = Path.Combine(data, "cards");
        try
        {
            var cards = CardDatabase.FromDirectory(directory);
            if (!cards.All().Any()) throw new InvalidDataException("No playable card definitions were found.");
            return cards;
        }
        catch (Exception error)
        {
            throw new InvalidDataException($"Could not load card data from '{directory}'. "
                + "Restore the data/cards folder from the same Pocket Engine release, then relaunch. " + error.Message, error);
        }
    }

    private static string FindData()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            string data = Path.Combine(directory.FullName, "data");
            if (File.Exists(Path.Combine(data, "rulesets", "pocket-v2.json"))) return data;
        }
        throw new DirectoryNotFoundException("Run the client from a Pocket Engine checkout with its data folder.");
    }
}
