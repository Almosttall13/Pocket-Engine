using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.LogicalTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The card renderer's checks from the card composition spec: golden images of a fixed set of cards in every tier (Basic, Stage 2,
/// Trainer, Tool, missing art, the longest English and Spanish names and 240-character attack text), a stress gallery, and the
/// data rules behind them (type colours and symbols from energy-types.json, typed weakness, text floors, Energy on the bottom edge).
/// Goldens are compared only with the bundled fonts, since a local Gill Sans Nova or Futura draws different pixels; run with
/// --update-goldens to rewrite them after an intended change.
/// </summary>
public static class CardFaceChecks
{
    // Goldens are compared as 4x4-pixel block averages, so glyph hinting and anti-aliasing that differ between Windows and Linux Skia
    // builds pass, while a moved slot, a wrong colour or a missing symbol does not.
    private const int Block = 4;
    private const int Tolerance = 24;             // per channel, on block averages
    private const double MaxDifferentShare = .02; // share of blocks allowed past the tolerance

    public static void Run(PreparedScenes scenes, bool updateGoldens)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        CheckData();
        var basis = scenes.English.Player.Active.Pokemon ?? throw new InvalidOperationException("The prepared scene has no Active Pokémon.");
        var cases = Cases(basis);
        string goldens = GoldenFolder();
        bool compare = ClientFonts.LocalFolder == null && !updateGoldens;
        if (ClientFonts.LocalFolder != null) Console.WriteLine("Card goldens skipped: local fonts are in use (" + ClientFonts.Identity + ").");
        Directory.CreateDirectory("artifacts");
        var failures = new List<string>();
        foreach (var (id, card, spanish, scale) in cases)
        {
            using var cache = new ArtworkCache();
            var art = scenes.Artwork.GetValueOrDefault(card.ArtworkKey);
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(12, 12, 12, 24), Background = ClientTheme.Brush("table") };
            var full = new CardFace(card, "full", spanish, scale, cache, art, () => true, ArtworkPriority.Full) { Width = 300, VerticalAlignment = VerticalAlignment.Top };
            var board = new CardFace(card, "board", spanish, scale, cache, art, () => true) { Width = 150, Height = 128, VerticalAlignment = VerticalAlignment.Top };
            var mini = new CardFace(card, "mini", spanish, scale, cache, art, () => true, ArtworkPriority.Hand) { Width = 84, Height = 118, VerticalAlignment = VerticalAlignment.Top };
            var back = CardFace.Back(scale); back.Width = 84; back.Height = 118; back.VerticalAlignment = VerticalAlignment.Top;
            panel.Children.Add(full); panel.Children.Add(board); panel.Children.Add(mini); panel.Children.Add(back);
            SceneTextBlock.SetLocale(panel, spanish ? "es" : "en");
            var host = new Window { Width = 700, Height = 470, Content = panel };
            host.Show(); Pump(art != null ? full : null, board, mini);
            CheckFace(id, card, full, scale); CheckFace(id, card, board, scale); CheckFace(id, card, mini, scale);
            if (full.IsPrinted) CheckPrinted(id, card, full, spanish);
            CheckEnergyEdge(id, card, board);
            if (board.IsPrinted) CheckBoard(id, card, board, spanish);
            string file = "card-" + id + ".png";
            using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered card frame."))
            {
                frame.Save(Path.Combine("artifacts", file), PngBitmapEncoderOptions.Default);
                string golden = Path.Combine(goldens, file);
                if (updateGoldens) frame.Save(golden, PngBitmapEncoderOptions.Default);
                else if (compare)
                {
                    if (!File.Exists(golden)) failures.Add(file + ": no golden image (run with --update-goldens)");
                    else if (Difference(frame, golden) is { } difference) failures.Add(file + ": " + difference);
                }
            }
            host.Close(); Dispatcher.UIThread.RunJobs();
        }
        BoardGalleries(scenes, cases, goldens, updateGoldens, compare, failures);
        CheckInspection(scenes, cases.Single(c => c.Id == "long-text-es-150").Card);
        CheckItalics(cases.Single(c => c.Id == "supporter").Card, cases.Single(c => c.Id == "stage2").Card);
        ToolMarkers(scenes);
        CheckModified(cases.Single(c => c.Id == "modified").Card, cases.Single(c => c.Id == "stage2").Card);
        if (failures.Count > 0) throw new InvalidOperationException("Card faces differ from their golden images (artifacts/card-*.png):\n" + string.Join("\n", failures));
        Console.WriteLine(updateGoldens ? $"Card goldens rewritten: {cases.Length} galleries in {goldens}."
            : $"Card renderer passed: {cases.Length} golden galleries (Full, Board, Mini, Back){(compare ? "" : " captured without comparison")}, type colours and symbols, typed weakness, text floors, Energy on the edge and overflow to details.");
    }

    /// <summary>The data the renderer draws from: every type has colours and a parsable symbol, every tier and kind has a template.</summary>
    private static void CheckData()
    {
        foreach (var type in Enum.GetValues<EnergyType>())
        {
            var style = ClientContent.EnergyTypes[type];
            var bounds = SemanticIcons.SymbolGeometry(type).Bounds;
            Require(bounds.Width > 6 && bounds.Height > 6 && bounds.Right <= 24.01 && bounds.Bottom <= 24.01 && bounds.X >= -.01 && bounds.Y >= -.01,
                type + " symbol does not fill its 24x24 box: " + bounds);
            Require(Color.Parse(style.FrameLight) != Color.Parse(style.FrameDark) || type == EnergyType.Colorless, type + " frame has one colour.");
        }
        var lightning = Color.Parse(ClientContent.EnergyTypes[EnergyType.Lightning].FrameDark);
        Require(lightning.R > 180 && lightning.G > 140 && lightning.B < 80, "A Lightning frame is not yellow: " + lightning);
        var templates = CardTemplates.Default;
        foreach (var tier in CardTemplates.TierNames) Require(templates.Tiers.ContainsKey(tier), "No template for tier " + tier);
        foreach (var tier in new[] { "full", "board", "mini" })
            foreach (var kind in CardTemplates.KindNames)
                Require(templates.Tier(tier).For(kind).Any(s => s.Name == "name") && templates.Tier(tier).For(kind).Any(s => s.Name == "art"),
                    tier + "/" + kind + " has no name or art slot.");
        // Every tag that changes a card is a tag a card can have, and has its words for screen readers.
        foreach (var tag in CardParts.Default.Tags.Keys)
            Require(ClientContent.HasText("en", "tag-" + tag) && ClientContent.HasText("es", "tag-" + tag), "The card tag " + tag + " has no text.");
        // A typo in a slot name is refused rather than silently drawing nothing.
        bool refused = false;
        try { CardTemplates.Parse(File.ReadAllText(TemplatePath()).Replace("\"weakness\":", "\"weakenss\":", StringComparison.Ordinal)); }
        catch (InvalidDataException) { refused = true; }
        Require(refused, "A template with an unknown slot name was accepted.");
    }

    private static (string Id, CardPresentation Card, bool Spanish, double Scale)[] Cases(CardPresentation basis)
    {
        CardFacePresentation Face(string name, string stage, int? hp, EnergyType[] types, EnergyType? weakness, int? retreat,
            CardRowPresentation[] attacks, CardRowPresentation[] abilities, string rules = "", string? evolvesFrom = null) =>
            new(name, hp == null ? "Trainer" : "Pokemon", stage, hp, [.. types], evolvesFrom, weakness, retreat, [.. attacks], [.. abilities], rules, [], 0)
            { WeaknessBonus = weakness == null ? null : 20 };
        CardPresentation Card(string id, CardFacePresentation face, string art = "golden:no-art", int damage = 0, EnergyType[]? energy = null) =>
            new("golden-" + id, "golden:" + id, face.Name, art, "", face.PrintedHp, damage, [.. energy ?? []], [], [], []) { Face = face };
        var basic = basis with { InstanceId = "golden-basic", Damage = 10, AttachedEnergy = [EnergyType.Lightning, EnergyType.Lightning], StatusConditions = [], StandingEffects = [] };
        basic = basic with { Face = basic.Face! with { Weakness = basic.Face.Weakness, WeaknessBonus = basic.Face.Weakness == null ? null : 20 } };
        var stage2 = Card("stage2", Face("Electrode Prime", "Stage2", 150, [EnergyType.Lightning], EnergyType.Fighting, 2,
            [new("attack:a", "Thunder Crash", "Flip a coin. If tails, this Pokémon also does 20 damage to itself.", [EnergyType.Lightning, EnergyType.Lightning, EnergyType.Colorless], 120)],
            [new("ability:a", "Static Field", "Once during your turn, you may attach a Lightning Energy from your discard pile to this Pokémon.", [], null)], evolvesFrom: "Voltorb Junior"),
            damage: 40, energy: [EnergyType.Lightning, EnergyType.Lightning, EnergyType.Colorless]);
        var trainer = Card("supporter", Face("Professor's Research", "Supporter", null, [], null, null, [], [], "Draw 2 cards."));
        var tool = Card("tool", Face("Giant Cape", "Tool", null, [], null, null, [], [], "The Pokémon this card is attached to gets +20 HP."));
        // A Stadium with art (centred in the round-cornered white frame), long effect text and an Energy word drawn as its icon.
        var stadium = Card("stadium", Face("Training Area", "Stadium", null, [], null, null, [], [],
            "Once during each player's turn, that player may attach a Grass Energy from their discard pile to 1 of their Benched Pokémon. "
            + "If they do, that Pokémon recovers 20 HP. Then, that player shuffles their deck and draws a card. This effect can't be used by a player whose Active Pokémon is an ex."), art: basis.ArtworkKey);
        var missing = basic with { InstanceId = "golden-missing", ArtworkKey = "golden:no-art" };
        var longEn = Card("long-en", Face("Team Rocket's Thieving Machine", "Tool", null, [], null, null, [], [], "Attach to 1 of your Pokémon. Whenever it attacks, look at your opponent's hand."));
        var longEs = Card("long-es", Face("Tanque de Energía Potenciadora del Pasado", "Tool", null, [], null, null, [], [], "Une esta carta a 1 de tus Pokémon."));
        string text240 = "Elige 1 de los Pokémon de tu rival. Durante el próximo turno de tu rival, ese Pokémon no puede atacar ni retirarse, y los ataques que use hacen 30 puntos de daño menos. Si este Pokémon tiene Energía, descarta 1 y roba 2 cartas ahora mismo.";
        var longText = Card("long-text", Face("Gardevoir de nombre largo", "Stage2", 190, [EnergyType.Psychic], EnergyType.Darkness, 2,
            [new("attack:x", "Psíquico ultradimensional de prueba", text240, [EnergyType.Psychic, EnergyType.Psychic, EnergyType.Colorless, EnergyType.Colorless, EnergyType.Colorless, EnergyType.Colorless], 150),
             new("attack:y", "Segundo ataque de comprobación", text240, [EnergyType.Psychic], 30)],
            [new("ability:x", "Habilidad de descripción extraordinariamente larga", text240, [], null)]),
            energy: [EnergyType.Psychic, EnergyType.Psychic, EnergyType.Psychic, EnergyType.Colorless, EnergyType.Colorless, EnergyType.Darkness, EnergyType.Darkness, EnergyType.Metal]);
        var stress = longText with { InstanceId = "golden-stress", Damage = 120, StatusConditions = [StatusCondition.Burned, StatusCondition.Poisoned], StandingEffects = ["Attack damage +10", "Retreat cost −1"],
            AttachedTools = ["t1", "t2", "t3", "t4"], MaxHp = 220, Face = longText.Face! with { EvolutionStackCount = 2, Traits = ["ex"] } };
        // A Mega ex: yellow outlined name without "ex", the Mega ex icon, the Mega banner naming its base Pokémon and the Mega ex rule.
        var mega = Card("mega", Face("Mega Cutiefly ex", "Basic", 170, [EnergyType.Psychic], EnergyType.Metal, 1,
            [new("attack:m", "Pollen Storm", "Your opponent's Active Pokémon is now Asleep.", [EnergyType.Psychic, EnergyType.Colorless], 90)], []) with { Traits = ["mega-ex"] });
        // A dual-type Mega ex (Mega Delphox ex, Fire and Psychic): both type symbols beside the HP, and the background split on the diagonal.
        var dual = Card("dual-type", Face("Mega Delphox ex", "Stage2", 210, [EnergyType.Fire, EnergyType.Psychic], EnergyType.Water, 2,
            [new("attack:d", "Mystic Flare", "Your opponent's Active Pokémon is now Burned and Confused.", [EnergyType.Fire, EnergyType.Psychic, EnergyType.Colorless], 110)], [],
            evolvesFrom: "Braixen") with { Traits = ["mega-ex"] });
        // The card tags: the Ultra Beast label beside the Evolves From bar; Future and Ancient with their own background and outlined text, on a dark and a light type.
        var ultraBeast = Card("ultra-beast", Face("Naganadel", "Stage1", 100, [EnergyType.Darkness], EnergyType.Fighting, 2,
            [new("attack:u", "Electro House", "Your opponent's Active Pokémon is now Poisoned.", [EnergyType.Darkness], 40)], [], evolvesFrom: "Poipole") with { Traits = ["ultra_beasts"] }, art: basis.ArtworkKey);
        var future = Card("future", Face("Iron Jugulis", "Basic", 100, [EnergyType.Darkness], EnergyType.Grass, 2,
            [new("attack:f", "Blasting Wind", "", [EnergyType.Darkness, EnergyType.Darkness, EnergyType.Colorless], 70)],
            [new("ability:f", "Automated Combat", "If this Pokémon is in the Active Spot and is damaged by an attack from your opponent's Pokémon, do 20 damage to the Attacking Pokémon.", [], null)]) with { Traits = ["future"] }, art: basis.ArtworkKey);
        var ancient = Card("ancient", Face("Koraidon ex", "Basic", 140, [EnergyType.Fighting], EnergyType.Psychic, 2,
            [new("attack:n", "Primal Charge", "During your next turn, this Pokémon can't attack.", [EnergyType.Fighting, EnergyType.Fighting, EnergyType.Colorless], 130)], []) with { Traits = ["ex", "ancient"] }, art: basis.ArtworkKey);
        // A Pokémon in play whose values the engine changed: Retreat Cost 2 → 0 (a Tool), the attack 1 [C] cheaper and +30 damage, +20 maximum HP.
        var modified = stage2 with
        {
            InstanceId = "golden-modified", MaxHp = 170,
            Face = stage2.Face! with
            {
                EffectiveRetreatCost = 0,
                Attacks = [stage2.Face.Attacks[0] with { EffectiveCost = [EnergyType.Lightning, EnergyType.Lightning], EffectiveDamage = 150 }],
            },
        };
        return
        [
            ("basic", basic, false, 1), ("stage2", stage2, false, 1), ("modified", modified, false, 1), ("supporter", trainer, false, 1), ("tool", tool, false, 1),
            ("missing-art", missing, false, 1), ("long-name-en", longEn, false, 1), ("long-name-es", longEs, true, 1),
            ("long-text-es-150", longText, true, 1.5), ("stress-es-150", stress, true, 1.5),
            ("mega", mega, false, 1), ("dual-type", dual, false, 1), ("stadium", stadium, false, 1),
            ("ultra-beast", ultraBeast, false, 1), ("future", future, false, 1), ("ancient", ancient, false, 1),
        ];
    }

    private static void CheckFace(string id, CardPresentation card, CardFace face, double scale)
    {
        Require(face.Bounds.Width > 0 && face.Bounds.Height > 0, id + "/" + face.TierName + " was not laid out.");
        var expectedKind = card.Face is { PrintedHp: not null } or { Types.Length: > 0 } ? "pokemon" : "trainer";
        Require(face.Kind == expectedKind, id + "/" + face.TierName + " drew the " + face.Kind + " template.");
        foreach (var text in face.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
        {
            // Essential text never drops below its floor: 9 dp before the user's text scale anywhere on a face. A one-line top row (name
            // and HP) may step back to the unscaled floor so a crowded name keeps its letters.
            bool topRow = new[] { "name", "hp" }.Any(n => face.SlotControl(n) is { } slot && (slot == text || slot.GetVisualDescendants().Contains(text)));
            Require(text.FontSize >= 9 * (topRow ? 1 : scale) - .01, $"{id}/{face.TierName}: '{text.Text}' is {text.FontSize:0.0} dp.");
            var origin = text.TranslatePoint(default, face);
            Require(origin is { } p && p.X >= -1 && p.X + text.Bounds.Width <= face.Bounds.Width + 1,
                $"{id}/{face.TierName}: '{text.Text}' leaves the card sideways.");
        }
        // The printed Full card is a baked picture: its symbols and text are checked on the card it was baked from (CheckPrinted).
        if (face.IsPrinted) return;
        if (card.Face is { Types.Length: > 0 } typed && face.TierName != "back" && !(face.TierName == "board" && scale >= 1.4))
            Require(face.GetVisualDescendants().Any(v => v.Name == "energy_" + typed.Types[0].ToString().ToLowerInvariant()), $"{id}/{face.TierName}: no type symbol.");
        if (face.TierName == "full" && card.Face?.Weakness is { } weak)
            Require(face.GetVisualDescendants().Count(v => v.Name == "energy_" + weak.ToString().ToLowerInvariant()) >= 1, id + "/full: weakness is not drawn as its type symbol.");
    }

    /// <summary>
    /// The printed Full Pokémon: baked once at the width it is shown at (rounded up to the bake step), and built from the layered parts with
    /// the type symbol on its disc, the weakness symbol, one retreat icon per Energy of the cost (none for 0) and every text inside its slot.
    /// The full-size card is saved as artifacts/printed-*.png for review.
    /// </summary>
    private static void CheckPrinted(string id, CardPresentation card, CardFace face, bool spanish)
    {
        Require(face.Bake is { } bake && bake.Bitmap.PixelSize.Width == PrintedCards.Bucket(face.Bounds.Width), id + "/full: the printed card is not baked at its shown width.");
        var printed = Printed(card, spanish);
        var parts = CardParts.Default;
        var cardFace = card.Face!;
        if (PrintedCard.TrainerKind(cardFace) is { } kind) { CheckTrainer(id, card, kind, printed, spanish); return; }
        int Symbols(string type) => printed.GetVisualDescendants().Count(v => v.Name == "energy_" + type);
        Require(Symbols(cardFace.Types[0].ToString().ToLowerInvariant()) >= 1, id + "/printed: no type symbol.");
        if (cardFace.Weakness is { } weak) Require(Symbols(weak.ToString().ToLowerInvariant()) >= 1, id + "/printed: no weakness symbol.");
        if (PrintedCard.SecondType(cardFace) is { } second)
        {
            // A dual-type Pokémon: both symbols on their own discs where the construction file puts them, the HP ending before them, and
            // the second background drawn.
            var secondDisc = printed.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "printed_second_type");
            Require(secondDisc?.GetVisualDescendants().Any(v => v.Name == "energy_" + second.ToString().ToLowerInvariant()) == true, id + "/printed: no second type symbol.");
            Require(printed.GetVisualDescendants().Any(v => v.Name == "part_second_type"), id + "/printed: no second type background.");
            var hp = printed.GetVisualDescendants().OfType<Control>().First(c => c.Name == "printed_hp_row");
            var hpRight = hp.TranslatePoint(new Point(hp.Bounds.Width, 0), printed)!.Value.X;
            var firstDisc = printed.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "printed_first_type");
            Require(firstDisc?.GetVisualDescendants().Any(v => v.Name == "energy_" + cardFace.Types[0].ToString().ToLowerInvariant()) == true, id + "/printed: no first type symbol.");
            Require(hpRight <= firstDisc!.TranslatePoint(default, printed)!.Value.X + 1, id + "/printed: the HP runs into the type symbols.");
        }
        int retreat = Math.Min(cardFace.RetreatCost ?? 0, parts.Icons["retreatIcons"].Count);
        var retreatTop = parts.Icons["retreatIcons"].First.Y;
        int drawn = printed.GetVisualDescendants().OfType<Control>().Count(c => c.Name == "energy_colorless" && c.TranslatePoint(default, printed) is { } p && Math.Abs(p.Y - retreatTop) < 1);
        Require(drawn == retreat, $"{id}/printed: {drawn} retreat icons for a cost of {retreat}.");
        foreach (var text in printed.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(t.Text)))
        {
            var origin = text.TranslatePoint(default, printed)!.Value;
            Require(origin.X >= -1 && origin.X + Math.Min(text.Bounds.Width, text.DesiredSize.Width) <= parts.Size.Width + 1, $"{id}/printed: '{text.Text}' leaves the card sideways.");
        }
        // ex and Mega ex: "ex" leaves the name for its icon at the icon's fixed height, and the rule banner (and Mega banner) is drawn.
        bool isMega = cardFace.Traits.Contains("mega-ex"), isEx = isMega || cardFace.Traits.Contains("ex");
        Control? Named(string name) => printed.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
        if (isEx)
        {
            var icon = Named(isMega ? "part_mega_ex_icon" : "part_ex_icon");
            Require(icon != null && Math.Abs(icon.TranslatePoint(default, printed)!.Value.Y - parts.Pieces[isMega ? "megaExIcon" : "exIcon"].At.Y) < 1, id + "/printed: the ex icon is missing or off its row.");
            Require(icon!.TranslatePoint(default, printed)!.Value.X > parts.Texts["name"].Rect.X, id + "/printed: the ex icon does not follow the name.");
            Require(Named(isMega ? "part_mega-ex-rule" : "part_ex-rule") != null && Named("printed_rule_text") != null, id + "/printed: no ex rule banner.");
        }
        Require((Named("part_mega_banner") != null) == isMega, id + "/printed: the Mega banner is " + (isMega ? "missing." : "drawn on a card that is not a Mega ex."));
        string megaBase = cardFace.Name.Replace("Mega ", "", StringComparison.Ordinal).Replace(" ex", "", StringComparison.Ordinal);
        if (isMega) Require(Named("printed_mega_base") is PrintedCard.OutlinedText { Text: var shown } && shown == megaBase, id + "/printed: the Mega banner does not name " + megaBase + ".");
        // A tag's label, its background and the outlined text, exactly on the cards whose tags ask for them.
        var tags = cardFace.Traits.Where(parts.Tags.ContainsKey).Select(t => parts.Tags[t]).ToArray();
        int Count(string name) => printed.GetVisualDescendants().Count(v => v.Name == name);
        Require(Count("part_tag") == tags.Length && Count("part_tag_background") == tags.Count(t => t.Background != null), id + "/printed: the tag labels or backgrounds are not those of the card's tags.");
        Require((Count("printed_halo") > 0) == (isMega || tags.Any(t => t.Outlined)), id + "/printed: the text outline is missing or drawn on a card that has none.");
        var credited = Printed(card, spanish, "Golden Artist");
        Require(credited.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "printed_credit") is { } credit
            && credit.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Select(r => r.Text).SequenceEqual([SceneText.T(spanish, "illustration-short"), " Golden Artist"])
            && credit.TranslatePoint(default, credited)!.Value.Y >= parts.Icons["weaknessIcons"].First.Y + parts.Icons["weaknessIcons"].Size, id + "/printed: no \"Illus.\" credit under the weakness bar.");
        printed = credited;
        Require(printed.RowsScale >= parts.Rows.MinScale - 1e-6 && printed.RowsScale <= 1, id + "/printed: rows scale " + printed.RowsScale + " is outside its range.");
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)parts.Size.Width, (int)parts.Size.Height), new Vector(96, 96));
        bitmap.Render(printed);
        bitmap.Save(Path.Combine("artifacts", "printed-" + id + ".png"), PngBitmapEncoderOptions.Default);
    }

    /// <summary>
    /// The printed Trainer: its kind's template, the kind's label in the kind's colour, "TRAINER", the name, the effect centred in its box
    /// and the kind's rule in the coloured box, every text inside the card; the credit under the weakness bar's spot when there is an artist.
    /// </summary>
    private static void CheckTrainer(string id, CardPresentation card, string kind, PrintedCard printed, bool spanish)
    {
        var parts = CardParts.Default;
        Control? Named(PrintedCard on, string name) => on.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
        Require(printed.IsTrainer && Named(printed, "part_trainer_" + kind) != null, id + "/printed: not drawn on the " + kind + " template.");
        Require(Named(printed, "printed_trainer_kind") is PrintedCard.OutlinedText label && label.Text == SceneText.T(spanish, "trainer-label-" + kind), id + "/printed: no Trainer kind label.");
        Require(Named(printed, "printed_trainer_super") is TextBlock { Text: var super } && super == SceneText.T(spanish, "trainer-supertype"), id + "/printed: no TRAINER label.");
        Require(Named(printed, "printed_name") is TextBlock { Text: var name } && name == card.Face!.Name, id + "/printed: the name is missing.");
        foreach (var (block, box) in new[] { ("printed_effect", "trainerEffect"), ("printed_rule_text", "trainerRule") })
        {
            var frame = Named(printed, block + "_box");
            Require(frame != null, id + "/printed: no " + block + ".");
            var shown = frame!; var at = shown.TranslatePoint(default, printed)!.Value;
            var rect = parts.Boxes[box];
            Require(at.X >= rect.X - 1 && at.Y >= rect.Y - 1 && at.Y + shown.Bounds.Height <= rect.Bottom + 1, id + "/printed: " + block + " leaves its box.");
            // Centred from top to bottom when it fits.
            if (!printed.RowsOverflow || block != "printed_effect")
                Require(Math.Abs(at.Y - rect.Y - (rect.Bottom - at.Y - shown.Bounds.Height)) < 2, id + "/printed: " + block + " is not centred in its box.");
            Require(Named(printed, block) is TextBlock { TextAlignment: TextAlignment.Justify }, id + "/printed: " + block + " is not justified.");
        }
        foreach (var text in printed.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(t.Text)))
        {
            var origin = text.TranslatePoint(default, printed)!.Value;
            Require(origin.X >= -1 && origin.X + Math.Min(text.Bounds.Width, text.DesiredSize.Width) <= parts.Size.Width + 1, $"{id}/printed: '{text.Text}' leaves the card sideways.");
        }
        var credited = Printed(card, spanish, "Golden Artist");
        Require(credited.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Name == "printed_credit"), id + "/printed: no \"Illus.\" credit.");
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)parts.Size.Width, (int)parts.Size.Height), new Vector(96, 96));
        bitmap.Render(credited);
        bitmap.Save(Path.Combine("artifacts", "printed-" + id + ".png"), PngBitmapEncoderOptions.Default);
    }

    /// <summary>
    /// The board cards on their own, larger, so each of the board card's elements is held to a golden image: the stage plate, the name
    /// (shrunk, or without its "ex" for the ex or Mega ex icon), the art in its hole under the art frame and the plain art background when
    /// there is no art, the weakness symbol and bonus or none, retreat icons from none to six, and the live HP badge (changed or not),
    /// damage, markers and attached Energy over the card. English at 1x and Spanish at 1.5x (artifacts/board-*.png).
    /// </summary>
    private static void BoardGalleries(PreparedScenes scenes, (string Id, CardPresentation Card, bool Spanish, double Scale)[] cases, string goldens,
        bool updateGoldens, bool compare, List<string> failures)
    {
        var pokemon = cases.Where(c => PrintedCards.PrintsOnBoard(c.Card)).Select(c => c.Card).ToList();
        var basic = cases.Single(c => c.Id == "basic").Card;
        // No weakness and no retreat; and the most retreat icons the bar holds.
        pokemon.Add(basic with { InstanceId = "golden-free", Damage = 0, AttachedEnergy = [], Face = basic.Face! with { Weakness = null, WeaknessBonus = null, RetreatCost = 0 } });
        pokemon.Add(basic with { InstanceId = "golden-heavy", Damage = 0, AttachedEnergy = [], Face = basic.Face! with { RetreatCost = 6 } });
        foreach (var (id, spanish, scale) in new[] { ("board-en", false, 1.0), ("board-es-150", true, 1.5) })
        {
            using var cache = new ArtworkCache();
            var panel = new WrapPanel { Margin = new Thickness(12, 12, 12, 40), Background = ClientTheme.Brush("table"), ItemSpacing = 14, LineSpacing = 40 };
            var faces = pokemon.Select(card => new CardFace(card, "board", spanish, scale, cache, scenes.Artwork.GetValueOrDefault(card.ArtworkKey), () => true)
                { Width = 200, Height = 200 * CardParts.Default.Board.Size.Height / CardParts.Default.Board.Size.Width, VerticalAlignment = VerticalAlignment.Top }).ToArray();
            foreach (var face in faces) panel.Children.Add(face);
            SceneTextBlock.SetLocale(panel, spanish ? "es" : "en");
            var host = new Window { Width = 1180, Height = 730, Content = panel };
            host.Show(); Pump(faces);
            foreach (var face in faces) CheckBoard(id + "/" + face.Card!.InstanceId, face.Card, face, spanish);
            string file = id + ".png";
            using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered board frame."))
            {
                frame.Save(Path.Combine("artifacts", file), PngBitmapEncoderOptions.Default);
                string golden = Path.Combine(goldens, file);
                if (updateGoldens) frame.Save(golden, PngBitmapEncoderOptions.Default);
                else if (compare)
                {
                    if (!File.Exists(golden)) failures.Add(file + ": no golden image (run with --update-goldens)");
                    else if (Difference(frame, golden) is { } difference) failures.Add(file + ": " + difference);
                }
            }
            host.Close(); Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// A Pokémon on the board: the simplified board card, baked at its shown width with the board card's proportions, with only the template's
    /// live slots over it (HP always; markers and Energy when the card has them) and nothing it prints drawn
    /// twice. The printed board card has the art box cut out of the layers under the art, no type symbol and no printed HP, the stage and
    /// the name (without "ex" beside its icon), the weakness symbol and one retreat icon per Energy of the cost, every text on the card.
    /// </summary>
    private static void CheckBoard(string id, CardPresentation card, CardFace face, bool spanish)
    {
        var parts = CardParts.Default.Board;
        Require(face.Bake is { } bake && bake.Bitmap.PixelSize.Width == PrintedCards.Bucket(face.Bounds.Width)
            && Math.Abs(bake.Bitmap.PixelSize.Height - bake.Bitmap.PixelSize.Width * parts.Size.Height / parts.Size.Width) <= 1, id + "/board: the board card is not baked at its shown width.");
        foreach (var slot in CardTemplates.Default.Tier("board").For("pokemon"))
            Require((face.SlotControl(slot.Name) != null) == (slot.Live && slot.Name switch
            {
                "hp" => true,
                "energy" => !card.AttachedEnergy.IsEmpty,
                "markers" => face.SlotControl("markers") != null,
                _ => false,
            }), id + "/board: the " + slot.Name + " slot is " + (face.SlotControl(slot.Name) != null ? "drawn" : "missing") + ".");
        // The bar is as wide as the badge, below the number, and filled by the share of the HP in play, bonuses included.
        var badge = (HpBadge)face.SlotControl("hp")!; int most = card.MaxHp ?? card.Face!.PrintedHp!.Value, left = Math.Max(0, most - card.Damage);
        Require(badge.Remaining == left && Math.Abs(badge.Share - left / (double)most) < 1e-6, $"{id}/board: the badge says {badge.Text} and {badge.Share:P0} instead of {left} of {most}.");
        Require(badge.BarBounds.Width == badge.Bounds.Width && badge.BarBounds.Height >= 3 - .01 && badge.BarBounds.Bottom <= badge.Bounds.Height + .01, id + "/board: the health bar is " + badge.BarBounds + ".");
        if (!card.StatusConditions.IsEmpty) Require(face.SlotControl("markers") != null, id + "/board: no markers for its conditions.");

        var printed = new PrintedCard(card, spanish, parts);
        printed.Measure(parts.Size); printed.Arrange(new Rect(parts.Size));
        Require(printed.IsBoard, id + "/board: not printed from the board construction.");
        Control? Named(string name) => printed.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
        var art = parts.Boxes["art"];
        foreach (var layer in parts.Layers)
        {
            var part = Named("part_" + layer.Name) ?? throw new InvalidOperationException(id + "/board: no " + layer.Name + " layer.");
            Require((part.Clip != null) == layer.Under, id + "/board: the " + layer.Name + " layer " + (layer.Under ? "does not leave the art box open." : "is cut."));
        }
        var cardFace = card.Face!;
        var discs = printed.GetVisualDescendants().OfType<Control>().Where(c => c.Name?.StartsWith("energy_", StringComparison.Ordinal) == true)
            .Select(c => (c.Name, At: c.TranslatePoint(default, printed)!.Value)).ToArray();
        Require(discs.All(d => d.At.Y > art.Bottom), id + "/board: a symbol is drawn above the bars (the board card has no type symbol, even with two types).");
        Require(Named("printed_hp") == null && Named("printed_hp_row") == null, id + "/board: HP is printed (it is live).");
        var weakIcons = parts.Icons["weaknessIcons"];
        int weakDrawn = discs.Count(d => Math.Abs(d.At.Y - weakIcons.First.Y) < 1 && d.At.X < parts.Icons["retreatIcons"].First.X - 1);
        Require(cardFace.Weakness is { } weak ? weakDrawn == 1 && discs.Any(d => d.Name == "energy_" + weak.ToString().ToLowerInvariant()) : weakDrawn == 0,
            id + "/board: the weakness symbol is wrong.");
        var retreat = parts.Icons["retreatIcons"];
        int cost = Math.Min(cardFace.RetreatCost ?? 0, retreat.Count);
        Require(discs.Count(d => d.Name == "energy_colorless" && Math.Abs(d.At.Y - retreat.First.Y) < 1 && d.At.X >= retreat.First.X - 1) == cost, id + "/board: retreat icons do not match a cost of " + cost + ".");
        bool isMega = cardFace.Traits.Contains("mega-ex"), isEx = isMega || cardFace.Traits.Contains("ex");
        Require(Named("printed_name") is PrintedCard.NameText { Text: var name } && name == PrintedCard.WithoutEx(cardFace.Name), id + "/board: the name is missing.");
        if (isEx) Require(Named(isMega ? "part_mega_ex_icon" : "part_ex_icon") is { } icon && icon.TranslatePoint(default, printed)!.Value.X > parts.Texts["name"].Rect.X
            && Math.Abs(icon.TranslatePoint(default, printed)!.Value.X - parts.Pieces[isMega ? "megaExIcon" : "exIcon"].At.X) < 1, id + "/board: the ex icon is missing or off its spot.");
        var texts = printed.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToArray();
        foreach (var label in new[] { SceneText.T(spanish, "weakness-short"), SceneText.T(spanish, "retreat-short") })
            Require(texts.Contains(label), id + "/board: no \"" + label + "\" label.");
        foreach (var text in printed.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(t.Text)))
        {
            var origin = text.TranslatePoint(default, printed)!.Value;
            Require(origin.X >= -1 && origin.X + Math.Min(text.Bounds.Width, text.DesiredSize.Width) <= parts.Size.Width + 1 && origin.Y >= -1 && origin.Y + text.Bounds.Height <= parts.Size.Height + 1,
                $"{id}/board: '{text.Text}' leaves the card.");
        }
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)parts.Size.Width, (int)parts.Size.Height), new Vector(96, 96));
        bitmap.Render(printed);
        bitmap.Save(Path.Combine("artifacts", "printed-board-" + id.Replace('/', '-') + ".png"), PngBitmapEncoderOptions.Default);
    }

    /// <summary>
    /// The attached Tool's marker, on the whole table at phone size (artifacts/tool-marker-*.png): the first Tool's art in the Tool frame
    /// where card-parts.json places it, on the screen's left for both players; a T when that Tool has no art; a +X badge only for more than
    /// one Tool; and a hit on it is a hit on the Pokémon's card.
    /// </summary>
    private static void ToolMarkers(PreparedScenes scenes)
    {
        var basis = scenes.English.Player.Active.Pokemon!;
        static ToolFacePresentation Tool(string key) => new(key, key, "Tool text");
        ToolFacePresentation cape = Tool("A2:A2-147"), eviolite = Tool("C1:C1-123"), none = Tool("golden:no-art");
        Require(scenes.Artwork.ContainsKey(cape.DefinitionKey) && scenes.Artwork.ContainsKey(eviolite.DefinitionKey), "The Tool marker check's Tools have no art.");
        CardPresentation Holder(string id, params ToolFacePresentation[] tools) =>
            basis with { InstanceId = id, AttachedTools = [.. tools.Select(t => t.Name)], Face = basis.Face! with { Tools = [.. tools], EvolutionStackCount = 1 } };
        var model = scenes.English with
        {
            Player = scenes.English.Player with
            {
                Active = new PokemonSlotPresentation(null, Holder("tools-one", eviolite)),
                Bench = [new(1, Holder("tools-two", cape, eviolite)), new(2, Holder("tools-no-art", none)), new(3, Holder("tools-none"))],
            },
            Opponent = scenes.English.Opponent with
            {
                Active = new PokemonSlotPresentation(null, Holder("tools-foe", cape)),
                Bench = [new(1, Holder("tools-foe-bench", eviolite)), new(2, Holder("tools-foe-none"))],
            },
        };
        foreach (var (id, scale, render) in new[] { ("en-360x640", 1.0, 1.0), ("en-render2", 1.0, 2.0), ("en-150-360x640", 1.5, 1.0) })
        {
            var view = new BattlefieldView(scenes with { English = model, Spanish = model }, false, scale);
            var host = new Window { Width = 360, Height = 640, Content = view };
            host.Show(); Pump(); host.SetRenderScaling(render); Pump(); Pump();
            using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered Tool marker frame."))
                frame.Save(Path.Combine("artifacts", "tool-marker-" + id + ".png"), PngBitmapEncoderOptions.Default);
            var construction = CardParts.Default.Board;
            foreach (var tile in view.Stage!.Tiles.Where(t => t.Card.InstanceId.StartsWith("tools-", StringComparison.Ordinal)))
            {
                string name = id + "/" + tile.Card.InstanceId;
                var tools = tile.Card.Face!.Tools;
                var marker = (tile.Parent as Grid)?.Children.OfType<ToolMarker>().SingleOrDefault();
                Require((marker != null) == (tools.Length > 0), name + ": the Tool marker does not follow its Tools.");
                if (marker == null) continue;
                var at = marker.Frame.TranslatePoint(default, tile)!.Value;
                double unit = tile.Bounds.Width / construction.Size.Width;
                Require(Math.Abs(at.X - construction.Tool.Frame.X * unit) <= 1.01 && Math.Abs(marker.Frame.Bounds.Width - construction.Tool.Frame.Width * unit) <= 1.01
                    && at.X < 0 && at.Y > tile.Bounds.Height / 3, name + ": the Tool frame is not at the card's lower left.");
                Require(marker.Frame.HasArtwork, name + ": the Tool frame did not load.");
                bool hasArt = tools[0].DefinitionKey != none.DefinitionKey;
                Require(marker.Artwork.HasArtwork == hasArt, name + ": the first Tool's art is " + (hasArt ? "missing." : "drawn from nowhere."));
                var texts = marker.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
                Require(texts.SequenceEqual(tools.Length > 1 ? ["+" + (tools.Length - 1)] : hasArt ? Array.Empty<string?>() : ["T"]), name + ": the marker shows '" + string.Join(",", texts) + "'.");
                // A point on the part that hangs outside the card.
                var point = marker.Frame.TranslatePoint(new Point(marker.Frame.Bounds.Width * .15, marker.Frame.Bounds.Height / 2), host)!.Value;
                Control? hit = host.InputHitTest(point) as Control;
                while (hit != null && !ReferenceEquals(hit, tile.Parent)) hit = hit.GetVisualParent() as Control;
                Require(hit != null, name + ": a touch on the Tool marker misses its Pokémon.");
            }
            // On a Bench of 3 a marker keeps clear of the card to its left and of that card's ring (owner, 2026-12-18); a bigger Bench may overlap.
            foreach (var side in new[] { "tools-foe", "tools-" })
            {
                var row = view.Stage.Tiles.Where(t => t.Card.InstanceId.StartsWith("tools-foe", StringComparison.Ordinal) == (side == "tools-foe")
                    && t.Bounds.Width < view.Stage.Bounds.Width * .3).Select(t => (Tile: t, At: new Rect(t.TranslatePoint(default, host)!.Value, t.Bounds.Size))).OrderBy(t => t.At.X).ToArray();
                for (int i = 1; i < row.Length; i++)
                    if ((row[i].Tile.Parent as Grid)?.Children.OfType<ToolMarker>().SingleOrDefault() is { } marker)
                    {
                        double gap = marker.Frame.TranslatePoint(default, host)!.Value.X - row[i - 1].At.Right;
                        Console.WriteLine($"Tool marker {id} {row[i].Tile.Card.InstanceId}: {gap:0.0} dp from the card to its left.");
                        Require(gap > CardTemplates.Default.Ring.StrongWidth, id + "/" + row[i].Tile.Card.InstanceId + ": the Tool marker reaches the next card's ring.");
                    }
            }
            host.Close(); Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>The printed card a face bakes, laid out at the construction size.</summary>
    private static PrintedCard Printed(CardPresentation card, bool spanish, string? artist = null)
    {
        var printed = new PrintedCard(card, spanish, artist: artist);
        printed.Measure(CardParts.Default.Size); printed.Arrange(new Rect(CardParts.Default.Size));
        return printed;
    }

    /// <summary>Attached Energy straddles the Board card's bottom edge.</summary>
    private static void CheckEnergyEdge(string id, CardPresentation card, CardFace board)
    {
        if (card.AttachedEnergy.IsEmpty) return;
        var row = board.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "attached_energy");
        var top = row.TranslatePoint(default, board)!.Value.Y;
        Require(top < board.Bounds.Height && top + row.Bounds.Height > board.Bounds.Height, id + ": attached Energy does not straddle the bottom edge.");
        bool grouped = card.AttachedEnergy.Length > CardTemplates.Default.Tier("board").For("pokemon").Single(s => s.Name == "energy").OverlapAbove;
        int icons = row.GetVisualDescendants().Count(v => v.Name?.StartsWith("energy_", StringComparison.Ordinal) == true);
        Require(icons == (grouped ? card.AttachedEnergy.Distinct().Count() : card.AttachedEnergy.Length), id + ": attached Energy drew " + icons + " symbols.");
    }

    /// <summary>
    /// Values the engine changed are drawn as they are now, each on the "changed" pill with the printed value as its tip, and the inspection says both in words;
    /// a card nothing changed draws no pill. Captured at phone size in English and in Spanish at 1.5x (artifacts/card-values-*.png).
    /// </summary>
    private static void CheckModified(CardPresentation modified, CardPresentation printed)
    {
        using var cache = new ArtworkCache();
        foreach (var (spanish, scale) in new[] { (false, 1.0), (true, 1.5) })
        {
            // The printed card draws printed values only: a card an effect changed bakes the same card as its printed copy, with no pills.
            // The live values are in the inspection's notes and the Active's action rows, checked below.
            var full = Printed(modified, spanish);
            Require(PrintedCard.Key(modified, spanish) == PrintedCard.Key(printed, spanish), "A card whose live values changed does not share its printed card's bake.");
            Require(!full.GetVisualDescendants().Any(v => v.Name is "retreat_changed" or "attack_cost_changed" or "attack_damage_changed"), "The printed card draws a changed pill.");
            Require(full.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Name == "printed_hp" && t.Text == "150"), "The printed card does not show the printed 150 HP.");
            var printedRows = full.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "printed_rows");
            // Card data writes "[L]" and "[ L ]" (Electrical Cord); both are the icon.
            Require(EnergyText.Parts("the [ L ] Pokémon, 2 [L] Energy", spanish).Select(p => p.Type).SequenceEqual([null, EnergyType.Lightning, null, EnergyType.Lightning, null]),
                "A spaced Energy bracket is not an icon.");
            Require(EnergyText.Parts("Energía Fuego, Energía de tipo Agua: 2", true).Select(p => p.Type).SequenceEqual([null, EnergyType.Fire, null, EnergyType.Water, null]),
                "A Spanish Energy type is not an icon.");
            // [L][L][C] printed, and the ability's "a Lightning Energy" drawn as the Lightning icon.
            Require(printedRows.GetVisualDescendants().Count(v => v.Name == "energy_lightning") == 3 && printedRows.GetVisualDescendants().Count(v => v.Name == "energy_colorless") == 1,
                "The printed cost is not [L][L][C], or the ability text's Lightning Energy is not an icon.");
            Require(!full.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Inlines?.OfType<global::Avalonia.Controls.Documents.Run>().Any(r => r.Text?.Contains("Lightning Energy", StringComparison.Ordinal) == true) == true),
                "The word Lightning was left in the text next to Energy.");

            var inspection = new CardInspection(modified, spanish, scale, cache, null, () => true, () => { });
            var phone = new Window { Width = 360, Height = 640, Content = inspection };
            phone.Show(); Pump();
            var notes = inspection.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
            Require(notes.Any(t => t.Contains(SceneText.T(spanish, "printed-retreat") + " 2", StringComparison.Ordinal)), "The inspection does not give the printed Retreat Cost.");
            Require(notes.Any(t => t.Contains(SceneText.T(spanish, "printed-damage") + " 120", StringComparison.Ordinal)), "The inspection does not give the printed damage.");
            using (var frame = phone.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered inspection frame."))
                frame.Save(Path.Combine("artifacts", "card-values-" + (spanish ? "es-150" : "en") + "-360x640.png"), PngBitmapEncoderOptions.Default);
            phone.Close(); Dispatcher.UIThread.RunJobs();

            PlateGeometry(modified, spanish, scale, cache);
            // An unmet cost greys what the attached Energy does not pay: its own type first, then Colorless with what is left.
            EnergyType l = EnergyType.Lightning, c = EnergyType.Colorless, w = EnergyType.Water;
            Require(CardActionRow.Unpaid([l, l, c], [l]).SequenceEqual([false, true, true]) && CardActionRow.Unpaid([l, l, c], [w, l]).SequenceEqual([false, true, false])
                && CardActionRow.Unpaid([c, c], [w]).SequenceEqual([false, true]), "The wrong Energy of an unmet cost is grey.");
            foreach (var (type, style) in ClientContent.EnergyTypes)
                foreach (string plate in new[] { style.Plate.Edge, style.Plate.Middle })
                {
                    var ink = CardInspection.Contrast(Color.Parse(style.Plate.Edge), CardTemplates.Default.Color("actionRowInk")) >= CardInspection.Contrast(Color.Parse(style.Plate.Edge), Colors.White)
                        ? CardTemplates.Default.Color("actionRowInk") : Colors.White;
                    Require(CardInspection.Contrast(Color.Parse(plate), ink) >= 4.5, "Text on the " + type + " plate is under 4.5:1 on " + plate + ".");
                }
            // So does the banner of an attack, on the attacker's own color, which nothing shows through.
            foreach (var type in ClientContent.EnergyTypes.Keys)
            {
                var (surface, ink) = AttackBanner.Colors(type);
                Require(surface.A == 255 && CardInspection.Contrast(surface, ink) >= 3, "An attack's name, which is large and bold, is under 3:1 on the " + type + " banner.");
            }
            // The Active card's action rows draw the same values on the same pill.
            ImmutableArray<ActionPresentation> none = [];
            var rows = new CardInspection(modified, spanish, scale, cache, null, () => true, () => { },
                rows: [new CardActionRow("attack", modified.Face!.Attacks[0], none), new CardActionRow("retreat", null, none)]);
            var active = new Window { Width = 360, Height = 640, Content = rows };
            active.Show(); Pump();
            var panel = rows.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "action_rows");
            foreach (var name in new[] { "attack_cost_changed", "attack_damage_changed" })
                Require(panel.GetVisualDescendants().Any(c => c.Name == name), "The action rows draw no " + name + " pill.");
            using (var frame = active.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered action-row frame."))
                frame.Save(Path.Combine("artifacts", "card-values-rows-" + (spanish ? "es-150" : "en") + "-360x640.png"), PngBitmapEncoderOptions.Default);
            active.Close(); Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// The action plates keep their places whatever they cost: retreat is one size and its word, and an attack's name, start at one x for 0 to 5
    /// Energy. Each Tool has a marker, up the left side in line with the plates. A Benched Pokémon's ability sits just under the art frame.
    /// </summary>
    private static void PlateGeometry(CardPresentation basis, bool spanish, double scale, ArtworkCache cache)
    {
        ImmutableArray<ActionPresentation> none = [];
        ToolFacePresentation[] tools = [new("A2:A2-147", "Giant Cape", "Tool text"), new("C1:C1-123", "Eviolite", "Tool text")];
        bool settled = false;
        CardInspection Show(CardPresentation card, CardActionRow[] rows, string? capture)
        {
            var shown = new CardInspection(card, spanish, scale, cache, null, () => true, () => { }, rows: rows);
            var window = new Window { Width = 360, Height = 640, Content = shown };
            window.Show(); Pump(); Pump();
            settled = shown.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "tool_letter").All(t => t is { IsVisible: true, IsMeasureValid: true, IsArrangeValid: true });
            if (capture != null)
            {
                using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered plate frame.");
                frame.Save(Path.Combine("artifacts", "plates-" + capture + (spanish ? "-es-150" : "-en") + ".png"), PngBitmapEncoderOptions.Default);
            }
            window.Close(); Dispatcher.UIThread.RunJobs();
            return shown;
        }
        static Rect Box(Control control, Visual to) => new(control.TranslatePoint(default, to)!.Value, control.Bounds.Size);
        static Control Named(CardInspection shown, string name) => shown.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
        var face = basis.Face! with { Tools = [] };
        (Rect Retreat, double Word, double Attack)? first = null;
        for (int cost = 0; cost <= 5; cost++)
        {
            var attack = face.Attacks[0] with { Cost = [.. Enumerable.Repeat(EnergyType.Lightning, cost)], EffectiveCost = null };
            var card = basis with { Face = face with { Attacks = [attack], RetreatCost = cost, EffectiveRetreatCost = null } };
            var shown = Show(card, [new CardActionRow("attack", attack, none), new CardActionRow("retreat", null, none)], cost == 5 ? "cost5" : null);
            var now = (Box(shown.ActionRows[1], shown), Box(Named(shown, "retreat_label"), shown).X, Box(Named(shown, "attack_label"), shown).X);
            first ??= now;
            Require(Math.Abs(now.Item1.X - first.Value.Retreat.X) < .5 && Math.Abs(now.Item1.Width - first.Value.Retreat.Width) < .5 && Math.Abs(now.Item1.Height - first.Value.Retreat.Height) < .5
                && Math.Abs(now.Item2 - first.Value.Word) < .5 && Math.Abs(now.Item3 - first.Value.Attack) < .5, $"A cost of {cost} moves or resizes the plates: {now} / {first}.");
        }
        // An attack that does no damage shows no number; damage changed from or to 0 still shows.
        foreach (var (printed, live, shows) in new (int? Printed, int? Live, string? Shows)[] { (0, null, null), (0, 0, null), (null, 0, null), (40, null, "40"), (0, 20, "20"), (40, 0, "0") })
        {
            var attack = face.Attacks[0] with { PrintedDamage = printed, EffectiveDamage = live, Cost = [EnergyType.Colorless], EffectiveCost = null };
            var shown = Show(basis with { Face = face with { Attacks = [attack] } }, [new CardActionRow("attack", attack, none)], null);
            var numbers = shown.ActionRows[0].GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => int.TryParse(t, out _)).ToArray();
            Require(numbers.SequenceEqual(shows == null ? [] : [shows]), $"Damage printed {printed}, now {live}, shows '{string.Join(",", numbers)}', not '{shows}'.");
        }
        // Damage that is counted shows its figure, with no pill: the engine's 0 is not a change.
        {
            var counted = face.Attacks[0] with { PrintedDamage = 0, EffectiveDamage = 0, DamagePer = 110, Cost = [EnergyType.Colorless], EffectiveCost = null };
            var button = Show(basis with { Face = face with { Attacks = [counted] } }, [new CardActionRow("attack", counted, none)], "counted").ActionRows[0];
            var figure = button.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "110×");
            Require(!button.GetVisualDescendants().Any(v => v.Name == "attack_damage_changed"), "Counted damage is not drawn as 110×.");
            Require(figure.TranslatePoint(new Point(figure.Bounds.Width, 0), button)!.Value.X <= button.Bounds.Width + .5, "110× runs off its plate.");
            var printed = Printed(basis with { Face = face with { Attacks = [counted] } }, spanish);
            Require(printed.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "110×"), "The printed card does not show 110×.");
        }
        // A cost that something in play brought to 0 shows nothing: no number and no pill.
        {
            var free = face.Attacks[0] with { Cost = [EnergyType.Colorless], EffectiveCost = [], PrintedDamage = null, EffectiveDamage = null };
            var shown = Show(basis with { Face = face with { Attacks = [free], RetreatCost = 2, EffectiveRetreatCost = 0 } }, [new CardActionRow("attack", free, none), new CardActionRow("retreat", null, none)], null);
            Require(shown.ActionRows.All(b => !b.GetVisualDescendants().Any(v => v is TextBlock { Text: "0" } || v.Name is "attack_cost_changed" or "retreat_changed")), "A cost of 0 is drawn.");
            var cheaper = Show(basis with { Face = face with { RetreatCost = 2, EffectiveRetreatCost = 1 } }, [new CardActionRow("retreat", null, none)], null);
            Require(cheaper.ActionRows[0].GetVisualDescendants().Any(v => v.Name == "retreat_changed"), "A changed Retreat Cost draws no pill.");
        }
        // Names stay on one line inside their plate, drawn smaller when they are long; a short one keeps its size.
        foreach (var (kind, text) in new[] { ("attack", "Extraordinarily Long Thunder Hammering"), ("ability", "Extraordinarily Long Thunder Hammering"), ("attack", "Bite") })
        {
            var named = new CardRowPresentation(kind + ":long", text, "", [EnergyType.Colorless], 120);
            var button = Show(basis, [new CardActionRow(kind, named, none)], null).ActionRows[0];
            var name = (TextBlock)button.GetVisualDescendants().OfType<Control>().First(c => c.Name == kind + "_label");
            var from2 = name.TranslatePoint(default, button)!.Value; var to = name.TranslatePoint(new Point(name.Bounds.Width, name.Bounds.Height), button)!.Value;
            double drawn = (to.Y - from2.Y) / name.Bounds.Height;
            Require(name.TextLayout.TextLines.Count == 1 && to.X <= button.Bounds.Width + .5 && (text == "Bite" ? drawn > .99 : drawn < .99), $"The name '{text}' ({kind}) is not one line that fits: ends at {to.X:0.#} of {button.Bounds.Width:0.#}, drawn at {drawn:0.##}.");
            if (kind == "attack") Require(button.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "120") is var hit && to.X <= hit.TranslatePoint(default, button)!.Value.X, "The name runs into the damage.");
        }
        // The attached Energy is a line under retreat from the plates' left edge: one each up to five, then one of each type with its count.
        foreach (var (energy, icons, counts) in new (EnergyType[] Energy, int Icons, string[] Counts)[]
        {
            ([], 0, []), ([EnergyType.Lightning], 1, []), ([EnergyType.Lightning, EnergyType.Water, EnergyType.Lightning, EnergyType.Water, EnergyType.Fire], 5, []),
            ([.. Enumerable.Repeat(EnergyType.Lightning, 4), EnergyType.Water, EnergyType.Water], 2, ["4", "2"]),
        })
        {
            var shown = Show(basis with { AttachedEnergy = [.. energy], Face = face }, [new CardActionRow("attack", face.Attacks[0], none), new CardActionRow("retreat", null, none)], energy.Length == 0 ? null : "energy" + energy.Length);
            var line = shown.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "attached_energy_line");
            Require((line != null) == (icons > 0), "The Energy line shows with no Energy, or not with some.");
            if (line == null) continue;
            Rect at = Box(line, shown), attack = Box(shown.ActionRows[0], shown), retreat = Box(shown.ActionRows[1], shown);
            Require(Math.Abs(at.X - attack.X) < .5 && at.Y >= retreat.Bottom && at.Y - retreat.Bottom < 8, $"The Energy line {at} is not just under retreat {retreat} on the plates' left edge {attack.X:0.#}.");
            var drawnCounts = line.GetVisualDescendants().OfType<Control>().Where(t => t.Name == "attached_energy_count").Select(t => global::Avalonia.Automation.AutomationProperties.GetName(t)!).ToArray();
            int drawnIcons = line.GetVisualDescendants().OfType<Border>().Count(b => b.CornerRadius.TopLeft == CardTemplates.Default.Actions.Cost);
            var parts = line.GetVisualDescendants().OfType<Control>().Where(c => c.Name == "attached_energy_count" || c is Border { CornerRadius.TopLeft: var round } && round == CardTemplates.Default.Actions.Cost).Select(c => Box(c, shown)).ToArray();
            Require(parts.All(p => p.Width > 4) && parts.Zip(parts.Skip(1)).All(p => p.First.Right <= p.Second.X + .5), "Energy icons and counts overlap: " + string.Join(" | ", parts) + ".");
            Require(drawnCounts.SequenceEqual(counts) && drawnIcons == icons, $"{energy.Length} Energy draw {drawnIcons} icons and counts '{string.Join(",", drawnCounts)}'.");
        }
        Show(basis with { AttachedEnergy = [.. Enumerable.Repeat(EnergyType.Darkness, 7)], Face = face with { Types = [EnergyType.Darkness] } }, [new CardActionRow("retreat", null, none)], "energy-dark");
        // The HP left covers the printed HP and type symbol, and leaves the name clear.
        foreach (var (most, damage, left) in new[] { (150, 0, "150"), (150, 130, "20"), (170, 10, "160") })
        {
            var shown = Show(basis with { MaxHp = most, Damage = damage, Face = face with { PrintedHp = 150 } }, [new CardActionRow("retreat", null, none)], damage == 130 ? "hp" : null);
            var badge = Named(shown, "live_hp"); var value = (TextBlock)Named(shown, "live_hp_value");
            double unit = shown.CardBounds.Width / 745;
            Point a = badge.TranslatePoint(default, shown)!.Value, b = badge.TranslatePoint(new Point(badge.Bounds.Width, badge.Bounds.Height), shown)!.Value;
            var printed = PrintedCard.HpAndType(face with { PrintedHp = 150 }, spanish);
            Require(value.Text == left && a.X <= shown.CardBounds.X + printed.X * unit && b.X >= shown.CardBounds.X + printed.Right * unit && a.Y <= shown.CardBounds.Y + printed.Y * unit && b.Y >= shown.CardBounds.Y + printed.Bottom * unit
                && a.X > shown.CardBounds.X + (printed.X - 14) * unit, $"The live HP '{value.Text}' at {a} to {b} does not cover the printed HP {printed}, or covers the name.");
        }
        // At the standard size in English the printed weakness bonus ("+20" ends at 300 of the card's 745) stays in view beside retreat.
        if (!spanish)
        {
            var bar = Show(basis, [new CardActionRow("retreat", null, none)], null);
            double end = bar.CardBounds.X + bar.CardBounds.Width * 300 / 745;
            Require(Box(bar.ActionRows[0], bar).X >= end, $"Retreat at {Box(bar.ActionRows[0], bar).X:0.#} covers the weakness bonus, which ends at {end:0.#}.");
        }
        var held = Show(basis with { Face = face with { Tools = [.. tools] } }, [new CardActionRow("attack", face.Attacks[0], none), new CardActionRow("retreat", null, none)], "tools");
        var letters = held.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "tool_letter").ToArray();
        Require(settled && letters.Length == 2, "A Tool marker without art does not settle to draw its T.");
        var markers = held.GetVisualDescendants().OfType<ToolMarker>().Select(m => Box(m, held)).ToArray();
        var top = Box(held.ActionRows[0], held);
        Require(markers.Length == 2 && markers.All(m => Math.Abs(m.X - top.X) < .5 && m.Bottom <= top.Y && m.Y >= held.CardBounds.Y) && markers[1].Bottom <= markers[0].Y,
            "The Tool markers do not stack above the plates on their left edge: " + string.Join(", ", markers) + " / " + top + ".");
        // An attack used from a card it evolved from (Memory Light, Celebi's Time Recall; issue 110) is a plate of its own after the card's attacks; its card is spoken, not drawn.
        var borrowed = new CardRowPresentation(CardRowPresentation.AttackRowId("bite", "C1:C1-075"), "Bite", "", [EnergyType.Colorless], 20) { FromCardKey = "C1:C1-075", FromName = "Larvitar" };
        var grown = Show(basis with { Face = face with { GrantedAttacks = [borrowed] } },
            [new CardActionRow("attack", face.Attacks[0], none), new CardActionRow("attack", borrowed, none), new CardActionRow("retreat", null, none)], "borrowed");
        string from = SceneText.T(spanish, "attack-from").Replace("{card}", "Larvitar");
        Require(grown.ActionRows.Count == 3 && grown.ActionRows[1].GetVisualDescendants().OfType<TextBlock>().All(t => t.Text != from)
            && global::Avalonia.Automation.AutomationProperties.GetName(grown.ActionRows[1])!.Contains(from, StringComparison.Ordinal), "A borrowed attack's plate draws which card it comes from, or does not speak it.");
        Require(grown.ActionRows[1].GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "20"), "A borrowed attack's plate does not show its damage.");
        Require(Box(grown.ActionRows[1], grown).Bottom <= Box(grown.ActionRows[2], grown).Y + .5, "A borrowed attack's plate overlaps retreat.");
        var bench = Show(basis with { Face = face with { Tools = [.. tools] } }, [new CardActionRow("ability", new CardRowPresentation("ability:a", "Static Field", "Once during your turn, you may attach a Lightning Energy.", [], null), none)], "bench");
        double frameBottom = bench.CardBounds.Y + bench.CardBounds.Height * 532 / 1040, under = Box(bench.ActionRows[0], bench).Y - frameBottom;
        Require(under is >= 0 and < 8, $"A Benched Pokémon's ability is {under:0.#} dp below the art frame.");
    }

    /// <summary>
    /// Text a card marks as italic (Sabrina, Alolan Muk) is drawn in italics with no tags left: on the printed card, on the template face, on an
    /// action plate and in the notes, and the words a screen reader gets have no tags either. Saved as artifacts/card-italics.png.
    /// </summary>
    private static void CheckItalics(CardPresentation trainer, CardPresentation pokemon)
    {
        const string Reminder = "(Your opponent chooses the new Active Pokémon.)";
        const string Marked = "Switch out your opponent's Active Pokémon to the Bench. <i>" + Reminder + "</i>";
        const string Both = "(both yours and your opponent’s)";
        void Check(Control root, string reminder, string where)
        {
            var blocks = root.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var runs = blocks.SelectMany(b => b.Inlines?.OfType<global::Avalonia.Controls.Documents.Run>() ?? []).ToArray();
            Require(!blocks.Any(b => b.Text?.Contains("<i>", StringComparison.Ordinal) == true) && !runs.Any(r => r.Text?.Contains('<') == true), where + " shows an italics tag.");
            Require(runs.Any(r => r.Text == reminder && r.FontStyle == FontStyle.Italic), where + " does not draw the reminder text in italics.");
            Require(runs.Any(r => r.Text != reminder && r.FontStyle == FontStyle.Normal), where + " draws all of the text in italics.");
        }
        var sabrina = trainer with { InstanceId = "italics-sabrina", DefinitionKey = "italics:sabrina", Name = "Sabrina", Face = trainer.Face! with { Name = "Sabrina", RulesText = Marked } };
        var muk = pokemon with { InstanceId = "italics-muk", DefinitionKey = "italics:muk", Face = pokemon.Face! with { Abilities =
            [pokemon.Face.Abilities[0] with { Text = "Basic Pokémon in play <i>" + Both + "</i> have no Abilities." }] } };
        Check(Printed(sabrina, false), Reminder, "The printed Trainer");
        Check(Printed(muk, false), Both, "The printed ability");
        Require(!PrintedCard.Describe(sabrina, false).Contains('<') && PrintedCard.Describe(sabrina, false).Contains(Reminder, StringComparison.Ordinal), "The spoken Trainer text has tags.");
        Require(!PrintedCard.Describe(muk, false).Contains('<'), "The spoken ability text has tags.");
        Check(new Border { Child = CardNotes.Wrapped(Marked, 14) }, Reminder, "The notes");

        using var cache = new ArtworkCache();
        var plate = new CardInspection(muk, false, 1, cache, null, () => true, () => { },
            rows: [new CardActionRow("ability", muk.Face.Abilities[0], [])]);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(12), Background = ClientTheme.Brush("table"), Children =
        {
            new Viewbox { Width = 360, Child = Printed(sabrina, false) }, new Viewbox { Width = 360, Child = Printed(muk, false) },
            new Border { Width = 360, Height = 640, Child = plate },
        } };
        var host = new Window { Width = 1140, Height = 680, Content = panel };
        host.Show(); Pump();
        Check(plate, Both, "The ability plate");
        using (var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered italics frame."))
            frame.Save(Path.Combine("artifacts", "card-italics.png"), PngBitmapEncoderOptions.Default);
        host.Close(); Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Text the Full face cannot hold is reachable in the inspection's scrollable details.</summary>
    private static void CheckInspection(PreparedScenes scenes, CardPresentation card)
    {
        using var cache = new ArtworkCache();
        var inspection = new CardInspection(card, true, 1.5, cache, null, () => true, () => { });
        var host = new Window { Width = 360, Height = 640, Content = inspection };
        host.Show(); Pump();
        Require(inspection.Face.RowsOverflow, "240-character rows at 1.5x fit the Full face; the overflow case is not exercised.");
        var complete = inspection.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "complete_text");
        Require(complete.IsVisible && complete.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == card.Face!.Attacks[0].Text),
            "Rows the Full face cut are not in the details.");
        host.Close(); Dispatcher.UIThread.RunJobs();
    }

    private static string? Difference(Bitmap frame, string goldenPath)
    {
        using var golden = new Bitmap(goldenPath);
        if (golden.PixelSize != frame.PixelSize) return $"size {frame.PixelSize} vs golden {golden.PixelSize}";
        byte[] a = Pixels(frame), b = Pixels(golden);
        int width = frame.PixelSize.Width, height = frame.PixelSize.Height, stride = width * 4;
        long blocks = 0, different = 0;
        for (int by = 0; by + Block <= height; by += Block)
            for (int bx = 0; bx + Block <= width; bx += Block)
            {
                blocks++;
                for (int channel = 0; channel < 3; channel++)
                {
                    int sumA = 0, sumB = 0;
                    for (int y = by; y < by + Block; y++)
                        for (int x = bx; x < bx + Block; x++) { int i = y * stride + x * 4 + channel; sumA += a[i]; sumB += b[i]; }
                    if (Math.Abs(sumA - sumB) > Tolerance * Block * Block) { different++; break; }
                }
            }
        double share = different / (double)blocks;
        return share > MaxDifferentShare ? $"{share:P2} of 4x4 blocks differ (allowed {MaxDifferentShare:P0})" : null;
    }

    private static byte[] Pixels(Bitmap bitmap)
    {
        int stride = bitmap.PixelSize.Width * 4;
        var bytes = new byte[stride * bitmap.PixelSize.Height];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            using (var context = new RenderTargetBitmap(bitmap.PixelSize, bitmap.Dpi))
            {
                using (var drawing = context.CreateDrawingContext()) drawing.DrawImage(bitmap, new Rect(bitmap.Size));
                context.CopyPixels(new PixelRect(bitmap.PixelSize), handle.AddrOfPinnedObject(), bytes.Length, stride);
            }
        }
        finally { handle.Free(); }
        return bytes;
    }

    private static void Pump(params Control?[] waitForArt)
    {
        var clock = Stopwatch.StartNew();
        do { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(20); }
        while (clock.ElapsedMilliseconds < 400 || clock.ElapsedMilliseconds < 5000 && waitForArt.OfType<CardFace>().Any(f => f.Artwork is { HasSource: true, HasArtwork: false }
            // A board card bakes in an idle moment after it is laid out, not during layout.
            || f.TierName == "board" && f.IsPrinted && f.Bake == null));
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
    }

    private static string GoldenFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "clients", "PocketEngine.Client.Smoke", "Golden");
            if (Directory.Exists(Path.Combine(directory.FullName, "clients", "PocketEngine.Client.Smoke"))) { Directory.CreateDirectory(candidate); return candidate; }
        }
        throw new DirectoryNotFoundException("No clients/PocketEngine.Client.Smoke folder above the app.");
    }

    private static string TemplatePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "clients", "PocketEngine.Client.Avalonia", "Assets", "Layout", "card-templates.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("card-templates.json not found above the app.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
