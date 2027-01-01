using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Changing one of the player's decks (Milestone 8 B4): the deck at the top, every card below. A tap adds a copy, the minus takes one out and a hold opens the card to read.
/// The name, the Energy types, copying and deleting are under Details. <see cref="DeckEditor"/> holds the deck and saves every change.
/// </summary>
internal sealed class DeckEditorPage : Grid
{
    private readonly TableContext _table;
    private readonly double _scale;
    private readonly Action _done;
    private readonly Func<bool> _copy, _delete, _shareable;
    private readonly Action _share;
    private readonly bool _imported;
    private readonly DeckHeader _header;
    private readonly DeckStrip _strip;
    private readonly TextBlock _empty, _status, _hint;
    private readonly Panel _deck;
    private readonly CardFinder _finder;
    private readonly Grid _details;
    private readonly ScrollViewer _detailsList;
    private readonly Button _detailsButton;
    private TextBox? _name;
    private Button? _code;
    private Dictionary<string, LibraryCard>? _library;
    private IInputPane? _keyboard;

    /// <param name="details">Opens on Details, as a new deck does.</param>
    /// <param name="done">Back to the list.</param>
    /// <param name="copy">Copies the deck and opens the copy; false when it could not be saved.</param>
    /// <param name="delete">Deletes the deck and goes back to the list; false when it could not be.</param>
    /// <param name="shareable">Whether the deck, as it is now, has a code to show.</param>
    /// <param name="share">Shows it.</param>
    /// <param name="imported">The deck came from a code: it is there to be kept or not, although nothing has been changed.</param>
    public DeckEditorPage(TableContext table, DeckEditor deck, bool details, Action<LibraryCard> read, Action done, Func<bool> copy, Func<bool> delete,
        Func<bool> shareable, Action share, bool imported = false)
    {
        _table = table; _scale = table.TextScale; Deck = deck; _done = done; _copy = copy; _delete = delete; _shareable = shareable; _share = share; _imported = imported;
        Name = "deck_editor";
        RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"); RowSpacing = 6;
        _detailsButton = ScreenParts.Button("deck_details", table.T("deck-details"), _scale);
        _detailsButton.Click += (_, _) => ShowDetails(!DetailsShown);
        var close = ScreenParts.Button("deck_done", table.T("done"), _scale);
        close.Click += (_, _) => { Leave(); _done(); };
        _header = new DeckHeader(table, deck.Option, deck.Limits);
        Children.Add(DeckHeader.Of(_header, _detailsButton, close));

        void Read(LibraryCard card) { if (card.Card.Face == null) return; _finder!.LeaveSearch(); read(card); }
        _strip = new DeckStrip(table, CardTapped, Read);
        _empty = SceneText.Prose(table.T("deck-empty"), 14 * _scale); _empty.Name = "deck_empty";
        _empty.HorizontalAlignment = HorizontalAlignment.Center; _empty.VerticalAlignment = VerticalAlignment.Center; _empty.TextAlignment = TextAlignment.Center;
        _deck = new Panel { Children = { _strip, _empty } };
        SetRow(_deck, 1); Children.Add(_deck);

        _finder = new CardFinder(table, CardTapped, Read, card => Deck.Copies(card.Key));
        _finder.Listed += () => { if (_library == null && !_finder.All.IsEmpty) { _library = _finder.All.ToDictionary(c => c.Key, StringComparer.Ordinal); Refresh(); } };
        _finder.FiltersToggled += Arrange;
        SetRow(_finder, 2); Children.Add(_finder);

        // Under the cards, so that a line more or less moves none of them.
        _status = SceneText.Prose("", 13 * _scale); _status.Name = "deck_status"; _status.Margin = new Thickness(4, 0);
        SetRow(_status, 3); Children.Add(_status);
        // Nothing on a card shows that holding opens it, least of all to a mouse.
        _hint = SceneText.Prose(table.T(OperatingSystem.IsAndroid() ? "deck-hint-touch" : "deck-hint-mouse"), 12 * _scale); _hint.Name = "deck_hint"; _hint.Margin = new Thickness(4, 0);
        SetRow(_hint, 4); Children.Add(_hint);

        _details = new Grid { Name = "deck_details_view", RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 6 };
        _detailsList = new ScrollViewer { Name = "deck_details_list", HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var cards = ScreenParts.Button("deck_cards", table.T("deck-cards"), _scale, primary: true);
        cards.MinHeight = 52; cards.HorizontalAlignment = HorizontalAlignment.Stretch;
        cards.Click += (_, _) => ShowDetails(false);
        SetRow(cards, 1); _details.Children.Add(_detailsList); _details.Children.Add(cards);
        SetRow(_details, 1); SetRowSpan(_details, 2); Children.Add(_details);
        if (details) FillDetails();
        _details.IsVisible = details;
        Arrange(); Refresh();
    }

    public DeckEditor Deck { get; }
    public CardFinder Finder => _finder;
    public DeckStrip Strip => _strip;
    public bool DetailsShown => _details.IsVisible;
    public string Status => _status.Text ?? "";

    /// <summary>One step back inside the editor: a question, the filters, Details. False when only the editor is left; the name is saved then.</summary>
    public bool Back()
    {
        if (DetailsShown && _name == null) { FillDetails(); return true; }
        if (DetailsShown) { ShowDetails(false); return true; }
        return _finder.Back();
    }

    /// <summary>The app goes to the background, and may not come back: a name being typed is kept.</summary>
    public void Pause() => CommitName();

    /// <summary>The editor is left for the list: a deck from a code is saved even if nothing in it was changed.</summary>
    public void Leave() { CommitName(); if (_imported) Deck.Keep(); }

    // ---- The cards ----

    internal void CardTapped(LibraryCard card, bool minus)
    {
        string? refused = null;
        if (minus) Deck.Remove(card.Key);
        else refused = Deck.Add(card.Key) switch
        {
            CardAdded.DeckFull => DeckWords.Say(_table, "deck-full", Deck.Limits.Size),
            CardAdded.NoMoreCopies => DeckWords.Say(_table, "deck-no-more-copies", Deck.Limits.MaxCopies, card.Card.Face?.Name ?? card.Card.Name),
            _ => null,
        };
        // The deck may hold another printing than the one tapped.
        Refresh(Deck.Held(card.Key) ?? card.Key, refused);
    }

    /// <summary>Draws the deck as it is now; <paramref name="said"/> takes the place of what is wrong with it until the next change.</summary>
    private void Refresh(string? changed = null, string? said = null)
    {
        _header.Show(Deck.Option);
        if (_library is { } library)
            _strip.Show([.. Deck.Contents.Cards.Where(c => c.Count > 0).GroupBy(c => c.Key).Select(same => (DeckHeader.Card(library, same.First()), same.Sum(c => c.Count)))], changed);
        _empty.IsVisible = Deck.Count == 0;
        if (_code != null) _code.IsEnabled = _shareable();
        _finder.CopiesChanged();
        string[] lines = [.. DeckWords.Problems(_table, Deck.Option, Deck.RulesetId)];
        _status.Text = Deck.SaveFailed ? _table.T("deck-not-saved") : said ?? string.Join(" · ", (lines.Length == 0 ? [_table.T("deck-ready")] : lines).Concat(DeckWords.Warnings(_table, Deck.Option)));
    }

    /// <summary>The filters and the on-screen keyboard leave little room, so the deck gives way to them.</summary>
    private void Arrange()
    {
        _finder.IsVisible = !DetailsShown;
        _hint.IsVisible = !DetailsShown && !_finder.FiltersShown && _keyboard?.State != InputPaneState.Open;
        _deck.IsVisible = !DetailsShown && !_finder.FiltersShown && _keyboard?.State != InputPaneState.Open;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _keyboard = TopLevel.GetTopLevel(this)?.InputPane;
        if (_keyboard != null) _keyboard.StateChanged += KeyboardChanged;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_keyboard != null) _keyboard.StateChanged -= KeyboardChanged;
        _keyboard = null;
        // The screen is left in any way: a name being typed is a change like any other.
        CommitName();
        base.OnDetachedFromVisualTree(e);
    }
    private void KeyboardChanged(object? sender, InputPaneStateEventArgs e) => Arrange();

    // ---- Details ----

    private void ShowDetails(bool shown)
    {
        CommitName();
        _name = null;
        if (shown) FillDetails();
        _details.IsVisible = shown;
        Arrange(); Refresh();
    }

    private void CommitName()
    {
        if (_name == null) return;
        Deck.Rename(_name.Text ?? "");
        if (_name.Text != Deck.Contents.Name) _name.Text = Deck.Contents.Name;
    }

    private void FillDetails()
    {
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(4, 0) };
        body.Children.Add(SceneText.Prose(_table.T("deck-name"), 13 * _scale));
        var name = _name = new TextBox { Name = "deck_rename", Text = Deck.Contents.Name, MaxLength = 40, FontSize = 15 * _scale, MinHeight = 48, VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(10), ContextFlyout = null };
        global::Avalonia.Automation.AutomationProperties.SetName(name, _table.T("deck-name"));
        void Renamed() { if (_name != name) return; CommitName(); Refresh(); }
        name.LostFocus += (_, _) => Renamed();
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Renamed(); e.Handled = true; } };
        body.Children.Add(name);

        body.Children.Add(SceneText.Prose(DeckWords.Say(_table, "deck-energy", Math.Min(DeckEditor.MaxEnergyTypes, Deck.Limits.MaxEnergyTypes)), 13 * _scale));
        var energy = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        FillEnergy(null);
        body.Children.Add(energy);

        if (Deck.Id != null || _imported)
        {
            var code = _code = ScreenParts.Button("deck_share", _table.T("deck-share"), _scale); code.HorizontalAlignment = HorizontalAlignment.Stretch; code.Margin = new Thickness(0, 12, 0, 0);
            code.IsEnabled = _shareable();
            code.Click += (_, _) => { CommitName(); _name = null; _share(); };
            body.Children.Add(code);
            var copy = ScreenParts.Button("deck_copy", _table.T("deck-copy"), _scale); copy.HorizontalAlignment = HorizontalAlignment.Stretch;
            copy.Click += (_, _) => { CommitName(); if (!_copy()) Refresh(said: _table.T("deck-not-saved")); };
            var delete = ClientTheme.Danger(ScreenParts.Button("deck_delete", _table.T("deck-delete"), _scale)); delete.HorizontalAlignment = HorizontalAlignment.Stretch;
            delete.Click += (_, _) => AskDelete();
            body.Children.Add(copy); body.Children.Add(delete);
        }
        _detailsList.Content = body;

        // The chosen types are ringed, and with as many as a deck may have the others wait. Filled again after every press.
        void FillEnergy(string? pressed)
        {
            energy.Children.Clear();
            foreach (string type in Deck.Limits.EnergyTypes)
            {
                var kind = DeckWords.Energy([type]).Single();
                bool chosen = Deck.Contents.EnergyTypes.Contains(type);
                var chip = ScreenParts.Disc("deck_energy_" + type, SceneText.Energy(kind, _table.Spanish), SemanticIcons.EnergyDisc(kind), _scale, chosen);
                chip.IsEnabled = chosen || Deck.TakesEnergy;
                chip.Click += (_, _) => { CommitName(); Deck.ToggleEnergy(type); Refresh(); FillEnergy(type); };
                energy.Children.Add(chip);
                if (type == pressed) Dispatcher.UIThread.Post(() => chip.Focus());
            }
        }
    }

    /// <summary>Deleting takes a second press, like Concede: the deck is gone for good.</summary>
    private void AskDelete()
    {
        CommitName(); _name = null;
        var question = SceneText.Prose(DeckWords.Say(_table, "deck-delete-confirm", Deck.Contents.Name), 15 * _scale); question.Name = "deck_delete_question";
        var confirm = ClientTheme.Danger(ScreenParts.Button("deck_delete_confirm", _table.T("deck-delete"), _scale)); confirm.HorizontalAlignment = HorizontalAlignment.Stretch;
        confirm.Click += (_, _) => { if (!_delete()) Refresh(said: _table.T("deck-not-deleted")); };
        var cancel = ScreenParts.Button("deck_delete_cancel", _table.T("cancel"), _scale); cancel.HorizontalAlignment = HorizontalAlignment.Stretch;
        cancel.Click += (_, _) => FillDetails();
        _detailsList.Content = new StackPanel { Spacing = 12, Margin = new Thickness(4, 0), Children = { question, confirm, cancel } };
    }
}
