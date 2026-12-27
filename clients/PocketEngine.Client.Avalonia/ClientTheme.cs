using System.Collections.Immutable;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Styling;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The table's colours, read from Assets/Theme/table-theme.json, and the button looks built from them. Code names a colour by its
/// role ("primary", "deck"); the data decides what it is.
/// </summary>
public static class ClientTheme
{
    /// <summary>Every colour role the client draws with.</summary>
    public static ImmutableArray<string> RequiredColors { get; } =
    [
        "table", "surface", "surfaceLine", "ink", "prose", "muted", "slotLine", "cardLine", "offer", "deck", "discard", "pileInk",
        "cardBack", "cardBackEdge", "pointWon", "pointOpen", "pointLine", "energyEmpty", "scrim", "scrimLight",
        "button", "buttonHover", "buttonPressed", "buttonLine", "buttonInk", "primary", "primaryHover", "primaryPressed", "primaryInk", "toolHover", "toolPressed",
        "menu", "menuHover", "menuPressed", "menuLine", "menuInk", "edgeTab", "hud", "hudInk", "hudMuted", "marker", "markerLine", "buff", "danger",
        "banner", "bannerInk", "tray", "slot", "trayLine", "slotInk", "affirm", "affirmPressed", "affirmInk", "playZone", "playZoneLine",
        "opponentTurn", "hit", "hitCore", "hitLine", "hitInk", "hitInkLight", "heal", "healSpark", "healStar", "healInk", "healInkLight", "momentLine", "knockout", "knockoutInk", "knockoutVeil", "momentNote", "momentNoteInk", "coinHeads", "coinTails", "coinLine", "coinInk",
    ];
    private static readonly Lazy<ImmutableDictionary<string, Color>> Packaged = new(() =>
    {
        using var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + "Theme/table-theme.json"));
        using var reader = new StreamReader(input);
        return Parse(reader.ReadToEnd());
    });
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IImmutableSolidColorBrush> BrushCache = new(StringComparer.Ordinal);

    public static ImmutableDictionary<string, Color> Palette => Packaged.Value;
    public static Color ColorOf(string role) => Palette.TryGetValue(role, out var color) ? color
        : throw new KeyNotFoundException("table-theme.json has no colour '" + role + "'.");
    /// <summary>A shared, immutable brush for a colour role.</summary>
    public static IBrush Brush(string role) => BrushCache.GetOrAdd(role, static key => new ImmutableSolidColorBrush(ColorOf(key)));

    public static ImmutableDictionary<string, Color> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var colors = ImmutableDictionary.CreateBuilder<string, Color>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (entry.Name.StartsWith('_')) continue;
            string text = entry.Value.GetString() ?? "";
            if (!global::Avalonia.Media.Color.TryParse(text, out var color)) throw new InvalidDataException("Theme colour '" + entry.Name + "' is not a colour: " + text);
            colors[entry.Name] = color;
        }
        var missing = RequiredColors.Where(role => !colors.ContainsKey(role)).ToArray();
        if (missing.Length > 0) throw new InvalidDataException("table-theme.json is missing: " + string.Join(", ", missing));
        return colors.ToImmutable();
    }

    /// <summary>Button looks: every button is a rounded, centred surface; class "primary" fills it, class "tool" leaves it bare until touched.</summary>
    public static Styles ButtonStyles()
    {
        var styles = new Styles();
        styles.Resources["ButtonBackgroundPointerOver"] = Brush("buttonHover");
        styles.Resources["ButtonBackgroundPressed"] = Brush("buttonPressed");
        styles.Resources["ButtonBackgroundDisabled"] = Brush("button");
        styles.Resources["ButtonBorderBrushPointerOver"] = Brush("buttonLine");
        styles.Resources["ButtonBorderBrushPressed"] = Brush("buttonLine");
        styles.Resources["ButtonBorderBrushDisabled"] = Brush("buttonLine");
        styles.Resources["ButtonForeground"] = Brush("buttonInk");
        styles.Resources["ButtonForegroundPointerOver"] = Brush("buttonInk");
        styles.Resources["ButtonForegroundPressed"] = Brush("buttonInk");
        styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("button")),
                new Setter(TemplatedControl.BorderBrushProperty, Brush("buttonLine")),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(10)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 4)),
            },
        });
        styles.Add(new Style(x => x.OfType<Button>().Class(":disabled")) { Setters = { new Setter(Visual.OpacityProperty, 0.5) } });
        styles.Add(new Style(x => x.OfType<Button>().Class("primary"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("primary")),
                new Setter(TemplatedControl.BorderBrushProperty, Brush("primaryPressed")),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(24)),
            },
        });
        // The Energy Zone stays fully drawn when it cannot be tapped: it still shows both players their Energy.
        styles.Add(new Style(x => x.OfType<Button>().Class("energy-source").Class(":disabled")) { Setters = { new Setter(Visual.OpacityProperty, 1.0) } });
        // The Active card's action rows grey their text and icons themselves and stay opaque over the card (board C1).
        styles.Add(new Style(x => x.OfType<Button>().Class("action-row").Class(":disabled")) { Setters = { new Setter(Visual.OpacityProperty, 1.0) } });
        styles.Add(new Style(x => x.OfType<Button>().Class("menu"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("menu")),
                new Setter(TemplatedControl.BorderBrushProperty, Brush("menuLine")),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(2)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(999)),
            },
        });
        // A command that ends the match (Concede): an outline in the danger colour.
        styles.Add(new Style(x => x.OfType<Button>().Class("danger"))
        {
            Setters = { new Setter(TemplatedControl.BorderBrushProperty, Brush("danger")), new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(2)) },
        });
        // Choice answers on the table: white pills, and a cyan pill for the affirmative answer (board G1).
        styles.Add(new Style(x => x.OfType<Button>().Class("pill"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("banner")),
                new Setter(TemplatedControl.BorderBrushProperty, Brush("banner")),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(999)),
            },
        });
        styles.Add(new Style(x => x.OfType<Button>().Class("affirm"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("affirm")),
                new Setter(TemplatedControl.BorderBrushProperty, Brush("banner")),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(2)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(999)),
            },
        });
        styles.Add(new Style(x => x.OfType<Button>().Class("tool"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brush("pointOpen")),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(24)),
            },
        });
        return styles;
    }

    /// <summary>Makes <paramref name="button"/> the primary action: filled, with its label in the primary ink.</summary>
    public static T Primary<T>(T button) where T : Button
    {
        button.Classes.Add("primary");
        button.Resources["ButtonBackgroundPointerOver"] = Brush("primaryHover");
        button.Resources["ButtonBackgroundPressed"] = Brush("primaryPressed");
        button.Resources["ButtonBackgroundDisabled"] = Brush("primary");
        button.Resources["ButtonBorderBrushPointerOver"] = Brush("primaryPressed");
        button.Resources["ButtonBorderBrushPressed"] = Brush("primaryPressed");
        button.Resources["ButtonBorderBrushDisabled"] = Brush("primaryPressed");
        // The label may sit inside a Viewbox or a panel; every text in it takes the primary ink.
        static void Ink(object? content)
        {
            switch (content)
            {
                case TextBlock text: text.Foreground = Brush("primaryInk"); break;
                case Viewbox box: Ink(box.Child); break;
                case Decorator decorator: Ink(decorator.Child); break;
                case Panel panel: foreach (var child in panel.Children) Ink(child); break;
            }
        }
        Ink(button.Content);
        return button;
    }

    /// <summary>The round menu button on the board.</summary>
    public static T Menu<T>(T button) where T : Button
    {
        button.Classes.Add("menu");
        button.Resources["ButtonBackgroundPointerOver"] = Brush("menuHover");
        button.Resources["ButtonBackgroundPressed"] = Brush("menuPressed");
        button.Resources["ButtonBorderBrushPointerOver"] = Brush("menuLine");
        button.Resources["ButtonBorderBrushPressed"] = Brush("menuLine");
        return button;
    }

    /// <summary>A command that ends the match, such as Concede: outlined in the danger colour.</summary>
    public static T Danger<T>(T button) where T : Button
    {
        button.Classes.Add("danger");
        button.Resources["ButtonBorderBrushPointerOver"] = Brush("danger");
        button.Resources["ButtonBorderBrushPressed"] = Brush("danger");
        button.Resources["ButtonBorderBrushDisabled"] = Brush("danger");
        return button;
    }

    /// <summary>The affirmative answer of a confirmation (Yes): a cyan pill with dark ink.</summary>
    public static T Affirm<T>(T button) where T : Button
    {
        button.Classes.Add("affirm");
        button.Resources["ButtonBackgroundPointerOver"] = Brush("affirmPressed");
        button.Resources["ButtonBackgroundPressed"] = Brush("affirmPressed");
        button.Resources["ButtonBackgroundDisabled"] = Brush("affirm");
        button.Resources["ButtonBorderBrushPointerOver"] = Brush("banner");
        button.Resources["ButtonBorderBrushPressed"] = Brush("banner");
        button.Resources["ButtonForegroundPointerOver"] = Brush("affirmInk");
        button.Resources["ButtonForegroundPressed"] = Brush("affirmInk");
        return button;
    }

    /// <summary>A bare toolbar button that only shows a surface while hovered or pressed.</summary>
    public static T Tool<T>(T button) where T : Button
    {
        button.Classes.Add("tool");
        button.Resources["ButtonBackgroundPointerOver"] = Brush("toolHover");
        button.Resources["ButtonBackgroundPressed"] = Brush("toolPressed");
        button.Resources["ButtonBackgroundDisabled"] = Brush("pointOpen");
        return button;
    }
}
