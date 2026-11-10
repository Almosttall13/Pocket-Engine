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
            var cards = CardDatabase.FromDirectory(Path.Combine(data, "cards"));
            var ruleset = Ruleset.LoadFromFile(Path.Combine(data, "rulesets", "pocket-v2.json"));
            var decks = Directory.GetFiles(Path.Combine(data, "decks"), "*.json")
                .OrderBy(path => path, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToArray();
            if (decks.Length == 0) throw new InvalidOperationException("No decks were found in data/decks.");
            Application.Run(new MatchForm(cards, ruleset, decks));
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Pocket Engine", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
