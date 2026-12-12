using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// While the content loads, the table's first build would otherwise do on the UI thread, one after another, work that depends on nothing
/// but the packaged assets: reading the theme, card templates and card parts, the Energy types and strings, and loading and shaping the
/// three fonts. The printed card's common parts are decoded too, for the first hand a match shows. The UI thread is idle until the content arrives (about two seconds on the reference phone), so that work is done then:
/// the data on a worker thread, the fonts on the UI thread at background priority. Each piece is the same lazily built value the table
/// uses, so nothing is built twice and a failure here is left for the table's own build to report.
/// </summary>
internal static class StartupWarmup
{
    private static int _started;

    public static void Start(bool spanish)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        _ = Task.Run(() =>
        {
            Try(() => _ = ClientTheme.Palette);
            Try(() => _ = CardTemplates.Default);
            Try(() => CardParts.Default.DecodeCommonParts());
            Try(() => _ = ClientContent.StringsFor(ClientContent.DefaultLocale));
            if (spanish) Try(() => _ = ClientContent.StringsFor("es"));
        });
        Dispatcher.UIThread.Post(() =>
        {
            Try(() => _ = ClientContent.EnergyTypes);
            // Each role's face is loaded and a sample shaped, so the table's first text finds the fonts and the shaper ready.
            Try(() => Shape(ClientFonts.Names, ClientFonts.NamesWeight, "Pokémon Energía ex"));
            Try(() => Shape(ClientFonts.Prose, ClientFonts.ProseWeight, "Roba una carta. Draw a card."));
            Try(() => Shape(ClientFonts.Numbers, ClientFonts.NumbersWeight, "0123456789 / +"));
        }, DispatcherPriority.Background);
    }

    private static void Shape(FontFamily family, FontWeight weight, string sample)
    {
        using var layout = new TextLayout(sample, new Typeface(family, FontStyle.Normal, weight), 14, Brushes.Black);
        _ = layout.Width;
    }

    private static void Try(Action warm)
    {
        try { warm(); }
        catch (Exception error) { Console.WriteLine("PocketEngine startup warm-up skipped: " + error.GetType().Name); }
    }
}
