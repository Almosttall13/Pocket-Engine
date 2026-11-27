using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        using var uiContext = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(uiContext);
        var errors = new ClientErrorReporter(message =>
            MessageBox.Show(message, "Pocket Engine", MessageBoxButtons.OK, MessageBoxIcon.Error));
        LocalCardArtwork? artwork = null;
        ClientProcessLifetime? lifetime = null;
        try
        {
            string data = FindData();
            var cards = LoadCards(data);
            var ruleset = Ruleset.LoadFromFile(Path.Combine(data, "rulesets", "pocket-v3.json"));
            var previousRuleset = Ruleset.LoadFromFile(Path.Combine(data, "rulesets", "pocket-v2.json"));
            var decks = Directory.GetFiles(Path.Combine(data, "decks"), "*.json")
                .OrderBy(path => path, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToArray();
            if (decks.Length == 0) throw new InvalidOperationException("No decks were found in data/decks.");
            artwork = new LocalCardArtwork(Path.Combine(data, "images"));
            var controller = new MatchController(cards, ruleset, Random.Shared.NextInt64, previousRuleset: previousRuleset);
            lifetime = new ClientProcessLifetime(controller, [("artwork", artwork.DisposeAsync)], errors.ReportShutdown,
                disposeDiagnostics: errors.Dispose);
            using var form = new MatchForm(new ContentCatalog(cards, ruleset, decks), controller: controller, artwork: artwork,
                closeMatch: lifetime.CloseAsync, reportError: errors.Report);
            errors.BindContext(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext());
            Application.Run(form);
        }
        catch (Exception error)
        {
            errors.Report(error, "starting the application");
        }
        finally
        {
            if (lifetime != null) lifetime.CompleteAfterMessageLoop();
            else { artwork?.Dispose(); errors.Dispose(); }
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
            if (File.Exists(Path.Combine(data, "rulesets", "pocket-v3.json"))) return data;
        }
        throw new DirectoryNotFoundException("Run the client from a Pocket Engine checkout with its data folder.");
    }
}
