using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>A deck that cannot be changed: a built-in one, with its cards to read and a copy to make, or one of the player's whose file is damaged, which can only be deleted.</summary>
internal sealed class DeckViewPage : Grid
{
    /// <param name="contents">What the deck holds; null when its file cannot be read.</param>
    /// <param name="copy">Copies the deck and opens the copy; false when it could not be saved.</param>
    /// <param name="delete">Deletes the deck; false when it could not be.</param>
    /// <param name="share">Shows the deck's code; null for a deck that has none.</param>
    public DeckViewPage(TableContext table, DeckOption deck, DeckContents? contents, string ruleset, Action<LibraryCard> read, Action back, Func<bool> copy, Func<bool> delete, Action? share)
    {
        double scale = table.TextScale;
        Name = "deck_view"; Deck = deck;
        RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"); RowSpacing = 6;
        var done = ScreenParts.Button("deck_back", table.T("back"), scale);
        done.Click += (_, _) => back();
        Children.Add(DeckHeader.Of(new DeckHeader(table, deck, table.Session!.DeckLimits(ruleset)), done));

        string problems = string.Join(" · ", DeckWords.Problems(table, deck, ruleset));
        var note = SceneText.Prose(problems, 14 * scale); note.Name = "deck_status"; note.IsVisible = problems.Length > 0; note.Margin = new Thickness(4, 0);
        SetRow(note, 2); Children.Add(note);
        Button action;
        if (contents != null)
        {
            var grid = Grid = new CardGrid(table.Artwork, table.Art, scale);
            var list = new ScrollViewer { Name = "deck_cards_list", Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            CardTaps.Watch(grid, list, grid.Hit, (card, _) => read(card), read);
            SetRow(list, 1); Children.Add(list);
            _ = Fill(table, grid, contents);
            action = ScreenParts.Button("deck_copy", table.T("deck-copy"), scale, primary: true);
            action.Click += (_, _) => { if (!copy()) Say(table.T("deck-not-saved")); };
        }
        else
        {
            action = ClientTheme.Danger(ScreenParts.Button("deck_delete", table.T("deck-delete"), scale));
            action.Click += (_, _) => { if (!delete()) Say(table.T("deck-not-deleted")); };
        }
        action.MinHeight = 52; action.HorizontalAlignment = HorizontalAlignment.Stretch;
        var actions = new StackPanel { Spacing = 6, Children = { action } };
        if (share != null)
        {
            var code = ScreenParts.Button("deck_share", table.T("deck-share"), scale);
            code.HorizontalAlignment = HorizontalAlignment.Stretch;
            code.Click += (_, _) => share();
            actions.Children.Insert(0, code);
        }
        SetRow(actions, 3); Children.Add(actions);
        void Say(string text) { note.Text = text; note.IsVisible = true; }
    }

    public DeckOption Deck { get; }
    /// <summary>The deck's cards; null for a deck that cannot be read.</summary>
    public CardGrid? Grid { get; }

    private static async Task Fill(TableContext table, CardGrid grid, DeckContents contents)
    {
        try
        {
            var library = (await table.Scenes!.Catalog!.LibraryAsync(CultureInfo.GetCultureInfo(SceneText.Locale(table.Spanish)))).ToDictionary(c => c.Key, StringComparer.Ordinal);
            // Every copy is a card of its own here: there is nothing to press on it.
            grid.Show([.. contents.Cards.SelectMany(c => Enumerable.Repeat(DeckHeader.Card(library, c), Math.Clamp(c.Count, 0, 99)))]);
        }
        catch (Exception error) { ClientErrors.Report("deck view", error); }
    }
}

/// <summary>The top of a deck's page: its name, how full it is and its Energy types.</summary>
internal sealed class DeckHeader : StackPanel
{
    private readonly DeckLimits _limits;
    private readonly TextBlock _name, _count;
    private readonly StackPanel _line;

    public DeckHeader(TableContext table, DeckOption deck, DeckLimits limits)
    {
        _limits = limits;
        VerticalAlignment = VerticalAlignment.Center; Margin = new Thickness(4, 0); Spacing = 2;
        _name = SceneText.Name("", 16 * table.TextScale); _name.Name = "deck_name";
        _count = SceneText.Number("", 14 * table.TextScale); _count.Name = "deck_count"; _count.VerticalAlignment = VerticalAlignment.Center;
        _line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        Children.Add(_name); Children.Add(_line);
        Show(deck);
    }

    public void Show(DeckOption deck)
    {
        _name.Text = deck.DisplayName; ToolTip.SetTip(_name, deck.DisplayName);
        _count.Text = string.Create(CultureInfo.InvariantCulture, $"{deck.CardCount} / {_limits.Size}");
        _line.Children.Clear();
        _line.Children.Add(_count); _line.Children.Add(DeckWords.Icons(deck.EnergyTypes, 18));
    }

    /// <summary>The header with its buttons at the right.</summary>
    public static Grid Of(DeckHeader header, params Button[] buttons)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*" + string.Concat(Enumerable.Repeat(",Auto", buttons.Length))), ColumnSpacing = 6 };
        row.Children.Add(header);
        for (int i = 0; i < buttons.Length; i++) { Grid.SetColumn(buttons[i], i + 1); row.Children.Add(buttons[i]); }
        return row;
    }

    /// <summary>A line of a deck as a card to draw; one this version does not have shows its name alone.</summary>
    public static LibraryCard Card(IReadOnlyDictionary<string, LibraryCard> library, DeckCard card) => library.GetValueOrDefault(card.Key)
        ?? new LibraryCard(new CardPresentation("library:" + card.Key, card.Key, card.Name, card.Key, "", null, 0, [], [], [], []), "", "");
}
