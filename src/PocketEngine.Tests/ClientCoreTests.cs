using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Xml.Linq;
using PocketEngine.App;
using PocketEngine.Client.Core;
using PocketEngine.Model;
using PocketEngine.Presentation;
using EnergyKind = PocketEngine.Presentation.EnergyType;
using EndReason = PocketEngine.Presentation.WinReason;

namespace PocketEngine.Tests;

/// <summary>
/// The client's no-UI core (Milestone 4 B1): its boundary, the session adapter's admission, the language it projects, the choice and
/// opening drafts, and the settings store. These run in the portable suite, on Ubuntu and Windows, with no window.
/// </summary>
public static class ClientCoreTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("APP-13 client core is portable: .NET 8, no packages, references App only, and its source names no UI or client assembly", CheckBoundary);
        yield return ("Client core (admission): input is admitted only for the acknowledged current stamp on the attached surface, never while peeking, suspended or after a newer publication", () => Complete(CheckAdmission()));
        yield return ("Client core (TD-05): a publication projects only the language on screen; the other is projected once when asked for, in the same stamp", () => Complete(CheckProjection()));
        yield return ("Client core (choice draft): the prepared deck search is a list pick, a toggle edits the session's draft through the engine, and the drafted answer can be sent", () => Complete(CheckChoiceDraft()));
        yield return ("Client core (choice layout): a confirmation, a pick of board Pokémon and a pick of hand cards are classified from the publication", () => Complete(CheckLayouts()));
        yield return ("Client core (choice draft): toggles, single picks, quantities and Energy types build the answer the engine expects", CheckDraftEditing);
        yield return ("Client core (choice draft): Energy is given and taken by tapping Pokémon, one more a tap, with its type where that has to be said", CheckEnergyOnPokemon);
        yield return ("Client core (choice draft): malformed choices are not supported", CheckSupported);
        yield return ("Client core (opening draft): a tap fills the Active, then the Bench; a full Bench moves nothing; the session sends the validated placement", () => Complete(CheckOpening()));
        yield return ("Client core (settings): language and text size round-trip beside the New match picks; a missing, corrupt or odd file reads as the defaults", CheckSettings);
        yield return ("Match history (M6 G4): the last 100 results survive a restart, newest first; a damaged file gives an empty list and takes new results", CheckHistoryFile);
        yield return ("Match history (M6 G4): a match started from decks is kept once when it ends, with its decks' names; a prepared match is not", () => Complete(CheckHistoryOfSession()));
        yield return ("Client core (M7 A3): the display watchdog and the opponent's next step allow for a chain of card motion that is playing, also the longest one at the slowest speed", () => Complete(CheckUnderway()));
    }

    private static void CheckBoundary()
    {
        string root = Path.Combine(World.RepoRoot(), "src/PocketEngine.Client.Core");
        var project = XDocument.Load(Path.Combine(root, "PocketEngine.Client.Core.csproj"));
        var references = project.Descendants().Where(e => e.Name.LocalName is "ProjectReference" or "Reference" or "FrameworkReference" or "PackageReference")
            .Select(e => (e.Attribute("Include")?.Value ?? "").Replace('\\', '/')).ToList();
        Check.True(references.Count == 1 && references[0].EndsWith("/PocketEngine.App/PocketEngine.App.csproj", StringComparison.Ordinal),
            "Client core references App only: " + string.Join(", ", references));
        Check.Eq("net8.0", project.Descendants("TargetFramework").Single().Value);
        Check.True(!project.Descendants().Any(e => e.Name.LocalName is "UseWindowsForms" or "UseWPF" or "UseMaui"), "no UI project switch");
        var sources = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj")).ToList();
        Check.True(sources.Count >= 5, "found the core's source");
        foreach (string file in sources)
        {
            string text = File.ReadAllText(file);
            Check.True(!System.Text.RegularExpressions.Regex.IsMatch(text, @"\b(?:Avalonia|SkiaSharp|Android|System\.Windows|System\.Drawing)\.\w"),
                "client core source names no UI framework: " + Path.GetFileName(file));
            Check.True(!text.Contains("PocketEngine.Client.Avalonia", StringComparison.Ordinal), "client core never reaches the scene: " + Path.GetFileName(file));
            Check.True(!System.Text.RegularExpressions.Regex.IsMatch(text, @"\bPocketEngine\.(?:Engine|Model|Actions|Ai|Events|Effects|Targeting|Util)\b"),
                "client core consumes App and Presentation, not engine types: " + Path.GetFileName(file));
        }
        // The assembly as built: nothing but App, Presentation, the engine (through App) and the framework.
        var loaded = typeof(ClientSession).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToList();
        Check.True(loaded.All(n => n is "PocketEngine.App" or "PocketEngine.Presentation" or "PocketEngine" || n.StartsWith("System", StringComparison.Ordinal)
            || n is "netstandard" or "mscorlib"), "client core assembly references: " + string.Join(", ", loaded));
    }

    private static async Task CheckAdmission()
    {
        using var host = new SingleThreadHost();
        var session = await host.On(() => new ClientSession(Catalog(), startScenario: ClientScenarios.Default));
        Check.True(!session.Started && session.Scenario == ClientScenarios.Default);
        await session.StartAsync(ClientScenarios.Default);
        var stamp = await host.On(() => DisplayStamp.Of(session.Project(false)!));
        Check.True(await host.On(() => session.Started && !session.CanAdmit(stamp)), "nothing is admitted before a surface is attached");
        long surface = await host.On(session.AttachSurface);
        Check.True(await host.On(() => !session.CanAdmit(stamp)), "nothing is admitted before the surface acknowledges the stamp it drew");
        await host.On(() => { session.Acknowledge(surface + 1, stamp); return 0; });
        Check.True(await host.On(() => !session.CanAdmit(stamp)), "another surface's acknowledgement admits nothing");
        await host.On(() => { session.Acknowledge(surface, stamp); return 0; });
        Check.True(await host.On(() => session.CanAdmit(stamp) && session.CurrentStamp == stamp), "the acknowledged current stamp is admitted");
        var older = stamp with { Revision = stamp.Revision - 1 };
        Check.True(await host.On(() => !session.CanAdmit(older)), "a stamp that is not the current one is refused");
        await host.On(() => { session.Peek(true); return 0; });
        Check.True(await host.On(() => !session.CanAdmit(stamp)), "peeking refuses input and asks for a new acknowledgement");
        await host.On(() => { session.Peek(false); session.Acknowledge(surface, stamp); return 0; });
        Check.True(await host.On(() => session.CanAdmit(stamp)));
        await host.On(() => { session.Suspend(surface); return 0; });
        Check.True(await host.On(() => !session.Active && !session.CanAdmit(stamp)), "a suspended surface admits nothing");
        await session.ResumeAsync(surface);
        stamp = (await host.On(() => session.CurrentStamp))!.Value;
        Check.True(await host.On(() => session.Active && !session.CanAdmit(stamp)), "a resumed surface waits for a new acknowledgement");
        await host.On(() => { session.Acknowledge(surface, stamp); return 0; });
        Check.True(await host.On(() => session.CanAdmit(stamp)));
        // A newer surface (Android activity recreation) replaces the old one: the old one's detach and acknowledgements do nothing.
        long newer = await host.On(session.AttachSurface);
        await host.On(() => { session.DetachSurface(surface); session.Acknowledge(surface, stamp); return 0; });
        Check.True(await host.On(() => session.Active && !session.CanAdmit(stamp)), "a replaced surface neither detaches nor admits");
        await host.On(() => { session.Acknowledge(newer, stamp); return 0; });
        Check.True(await host.On(() => session.CanAdmit(stamp)));
        // Ending the turn publishes a newer stamp: the one on screen is no longer admitted.
        var end = await host.On(() => session.Project(false)!.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn).Id);
        Check.True(await session.SubmitAsync(stamp, end), "the admitted end-turn action is sent");
        Check.True(await host.On(() => !session.CanAdmit(stamp)), "a sent stamp is not admitted again");
        Check.True(!await session.SubmitAsync(stamp, end), "the same stamp cannot be sent twice");
        await session.CloseAsync();
    }

    private static async Task CheckProjection()
    {
        using var host = new SingleThreadHost();
        var session = await host.On(() => new ClientSession(Catalog(), startScenario: ClientScenarios.Default));
        await host.On(session.AttachSurface);
        int publications = 0;
        await host.On(() => { session.Controller.ViewChanged += () => publications++; return 0; });
        int before = await host.On(() => session.Projections);
        await session.StartAsync(ClientScenarios.Default);
        int published = await host.On(() => publications);
        Check.True(published >= 1, "the start published the table");
        Check.Eq(before + published, await host.On(() => session.Projections), "each publication projected one language, not two");
        var english = await host.On(() => session.Project(false)!);
        int afterEnglish = await host.On(() => session.Projections);
        Check.Eq(before + published, afterEnglish, "the language on screen was projected at publication, not again when read");
        var spanish = await host.On(() => session.Project(true)!);
        Check.Eq(afterEnglish + 1, await host.On(() => session.Projections), "Spanish is projected once, when it is asked for");
        Check.True(ReferenceEquals(spanish, await host.On(() => session.Project(true))), "and kept until the next publication");
        Check.Eq(DisplayStamp.Of(english), DisplayStamp.Of(spanish), "both languages show the same stamp");
        Check.True(english.Decision!.Prompt != spanish.Decision!.Prompt, "the Spanish table is worded in Spanish: " + spanish.Decision.Prompt);
        // Spanish is now on screen: the next publication projects Spanish only.
        int beforeRestart = await host.On(() => session.Projections);
        publications = 0;
        await session.StartAsync(ClientScenarios.Default);
        int republished = await host.On(() => session.Projections);
        Check.Eq(beforeRestart + await host.On(() => publications), republished, "one projection per publication with Spanish on screen");
        var latest = await host.On(() => session.Project(true)!);
        Check.Eq(republished, await host.On(() => session.Projections), "after the switch, Spanish is what publications project");
        Check.True(latest.Decision!.Prompt == spanish.Decision.Prompt);
        await host.On(() => session.Project(false));
        Check.Eq(republished + 1, await host.On(() => session.Projections), "English is projected on demand once Spanish is on screen");
        await session.CloseAsync();
    }

    private static async Task CheckChoiceDraft()
    {
        using var host = new SingleThreadHost();
        var session = await host.On(() => new ClientSession(Catalog(), startScenario: "03-choice"));
        long surface = await host.On(session.AttachSurface);
        await session.StartAsync("03-choice");
        var model = await host.On(() => session.Project(false)!);
        var choice = model.Decision!.Choice!;
        Check.True(ChoiceDraft.IsSupported(choice));
        Check.Eq(ChoiceLayout.List, ChoiceDraft.Classify(model, choice), "the prepared deck search is drawn as a list");
        var draft = await host.On(() => ChoiceDraft.Of(choice, session));
        Check.Eq(0, draft.Count, "nothing is picked yet");
        var picks = draft.Entries.Take(Math.Max(1, choice.MinCount)).ToList();
        foreach (var entry in picks) draft.Toggle(entry.Id);
        var stamp = DisplayStamp.Of(model);
        await host.On(() => { session.Acknowledge(surface, stamp); return 0; });
        await session.EditChoiceAsync(stamp, draft.Answer());
        var edited = await host.On(() => ChoiceDraft.Of(choice, session));
        Check.True(picks.All(p => edited.IsSelected(p.Id)) && edited.Count == picks.Count, "the session holds the edited draft");
        Check.Eq(choice.ContextId, (await host.On(() => session.ChoiceDraftAnswer))!.ContextId);
        Check.True(await host.On(() => session.CanSubmit), "the engine validated the drafted answer: " + await host.On(() => session.ValidationText));
        var next = await host.On(() => DisplayStamp.Of(session.Project(false)!));
        await host.On(() => { session.Acknowledge(surface, next); return 0; });
        Check.True(await session.SubmitChoiceAsync(next), "the drafted answer is sent");
        Check.True(await host.On(() => session.Project(false)!.Decision?.Choice?.ContextId != choice.ContextId), "the choice is answered");
        await session.CloseAsync();
    }

    private static async Task CheckLayouts()
    {
        var catalog = Catalog();
        var english = System.Globalization.CultureInfo.GetCultureInfo("en");
        var confirm = (await catalog.PreviewAsync("04-yes-no", [english]))[0];
        Check.Eq(ChoiceLayout.Confirm, ChoiceDraft.Classify(confirm, confirm.Decision!.Choice!));
        // An offer to use an Ability is made on its card, when that card and Ability are the viewer's in play.
        var able = confirm.Player.Active.Pokemon! with { InstanceId = "able", Face = confirm.Player.Active.Pokemon!.Face! with { Abilities = [new CardRowPresentation("ability:x", "X", "", [], null)] } };
        var withAble = confirm with { Player = confirm.Player with { Active = confirm.Player.Active with { Pokemon = able } } };
        ChoiceLayout Offer(string card, string row) => ChoiceDraft.Classify(withAble, confirm.Decision!.Choice! with { AbilityOffer = new(card, row, [true]) });
        Check.Eq(ChoiceLayout.Ability, Offer("able", "ability:x"));
        Check.Eq(ChoiceLayout.Confirm, Offer("able", "ability:y"), "an Ability the card does not show stays a yes or no");
        Check.Eq(ChoiceLayout.Confirm, Offer("elsewhere", "ability:x"), "so does one on no card in play");
        var board = (await catalog.PreviewAsync("05-board-pick", [english]))[0];
        Check.Eq(ChoiceKindView.Select, board.Decision!.Choice!.Kind);
        Check.Eq(ChoiceLayout.Board, ChoiceDraft.Classify(board, board.Decision.Choice));
        Check.True(new ChoiceDraft(board.Decision.Choice, null).ResolvesOnPick, "a pick of one board Pokémon answers at once");
        // A pick of cards in the hand, and one that mixes the hand with something else (which falls back to a list).
        var hand = board.Hand.Cards;
        Check.True(hand.Length >= 2, "the board-pick fixture has a hand");
        var handPick = new ChoicePresentation("hand", ChoiceKindView.Instance, "Pick", 1, 1,
            [.. hand.Select(c => new ChoiceOptionPresentation(c.InstanceId, c.Name, c.InstanceId) { Card = c })], [], null);
        Check.Eq(ChoiceLayout.Hand, ChoiceDraft.Classify(board, handPick));
        var mixed = handPick with { Options = handPick.Options.Add(new ChoiceOptionPresentation("deck-card", "Deck card", "deck-card")) };
        Check.Eq(ChoiceLayout.List, ChoiceDraft.Classify(board, mixed));
        // The same cards as a select of one each (a cost to discard) are picked in the hand too, and Energy on Pokémon in play is picked on them.
        var select = new ChoicePresentation("select", ChoiceKindView.Select, "Discard", 1, 2, [],
            [.. hand.Select(c => new ChoiceCandidatePresentation("card:" + c.InstanceId, c.Name, 1, c.InstanceId) { Card = c, IsCardSelection = true })], null);
        Check.Eq(ChoiceLayout.Hand, ChoiceDraft.Classify(board, select));
        var active = board.Player.Active.Pokemon!;
        var attached = select with { Candidates = [new("energy:" + active.InstanceId + ":fire", "Fire", 2, null) { Host = active, Energy = EnergyKind.Fire }] };
        Check.Eq(ChoiceLayout.Board, ChoiceDraft.Classify(board, attached));
        var discarded = attached with { Candidates = [new("energy:discard:A:fire", "Fire", 2, null) { Energy = EnergyKind.Fire }] };
        Check.Eq(ChoiceLayout.List, ChoiceDraft.Classify(board, discarded), "Energy in the discard pile is on no Pokémon");
        var division = (await catalog.PreviewAsync("08-energy-division", [english]))[0];
        Check.Eq(ChoiceLayout.Board, ChoiceDraft.Classify(division, division.Decision!.Choice!), "an Energy division is made on the Pokémon");
        Check.True(division.Decision.Choice!.Source?.Length > 0, "a question names the card that asks it");
        var energy = handPick with { Kind = ChoiceKindView.EnergyType };
        Check.Eq(ChoiceLayout.List, ChoiceDraft.Classify(board, energy));
    }

    private static void CheckDraftEditing()
    {
        ChoiceOptionPresentation O(string id) => new(id, id.ToUpperInvariant(), null);
        var single = new ChoicePresentation("c1", ChoiceKindView.Instance, null, 1, 1, [O("a"), O("b")], [], null);
        var draft = new ChoiceDraft(single, null);
        draft.Toggle("a"); draft.Toggle("b");
        Check.Seq(["b"], draft.Picked.Select(e => e.Id), "a single pick replaces the previous one");
        draft.Toggle("b");
        Check.Eq(0, draft.Count, "a second tap takes the pick back");
        var many = single with { MinCount = 0, MaxCount = 3, Options = [O("a"), O("b"), O("c")] };
        draft = new ChoiceDraft(many, ChoiceAnswer.ForInstances("c1", ["c", "a"]));
        Check.Seq(["c", "a"], draft.Picked.Select(e => e.Id), "picks keep their order from the answer");
        draft.Toggle("b");
        Check.Seq(["c", "a", "b"], draft.Answer().InstanceIds!.Value, "the answer lists the picks in the order they were made");
        draft.Clear();
        Check.Eq(0, draft.Answer().InstanceIds!.Value.Length);
        var select = new ChoicePresentation("c2", ChoiceKindView.Select, null, 1, 3, [], [new("x", "X", 2, null), new("y", "Y", 1, null)], null);
        draft = new ChoiceDraft(select, null);
        Check.True(draft.Quantity && !draft.ResolvesOnPick);
        draft.Step("x", 5); draft.Step("y", 1); draft.Step("y", -3);
        Check.Eq(2, draft.CountOf("x"), "a count stops at the entry's limit");
        Check.Eq(0, draft.CountOf("y"), "and at zero");
        Check.Seq([new ChoiceQuantity("x", 2)], draft.Answer().Selected!.Value);
        var distribute = select with { ContextId = "c3", Kind = ChoiceKindView.Distribute, Allocation = new AllocationView(2) };
        draft = new ChoiceDraft(distribute, ChoiceAnswer.ForAllocations("c3", [new("y", 1)]));
        draft.Toggle("x");
        Check.True(draft.Answer().Allocations!.Value.ToHashSet().SetEquals([new ChoiceQuantity("x", 1), new ChoiceQuantity("y", 1)]));
        var type = new ChoicePresentation("c4", ChoiceKindView.EnergyType, null, 1, 1, [O("fire"), O("water")], [], null);
        draft = new ChoiceDraft(type, null);
        draft.Toggle("fire"); draft.Toggle("water"); draft.Toggle("water");
        Check.Eq("water", draft.Answer().EnergyOptionId, "an Energy type is always one pick, and tapping it again keeps it");
        Check.Eq(0, ChoiceDraft.Of(type, null).Count, "no session, no draft");
    }

    private static void CheckEnergyOnPokemon()
    {
        CardPresentation Pokemon(string id) => new(id, "X:" + id, id, id, "", null, 0, [], [], [], []);
        CardPresentation a = Pokemon("a"), b = Pokemon("b");
        ChoiceCandidatePresentation On(CardPresentation host, EnergyKind type, int limit, string prefix = "energy") =>
            new(prefix + ":" + host.InstanceId + ":" + type, type.ToString(), limit, null) { Host = host, Energy = type };
        // Two of one type to divide: a tap gives one more; with nothing left, a tap on a Pokémon takes back what it got.
        var divide = new ChoicePresentation("d", ChoiceKindView.Distribute, null, 2, 2, [],
            [new("pokemon:a", "a", 2, "a") { Card = a, Energy = EnergyKind.Fire }, new("pokemon:b", "b", 2, "b") { Card = b, Energy = EnergyKind.Fire }], new AllocationView(2));
        var draft = new ChoiceDraft(divide, null);
        Check.True(draft.OnPokemon && !draft.AsksType && draft.NextType == null && !draft.ResolvesOnPick);
        draft.TapPokemon("a", null); draft.TapPokemon("a", null);
        Check.Eq(2, draft.CountOf("pokemon:a"));
        Check.True(!draft.CanTap("b", null) && draft.CanTap("a", null), "nothing is left to give, and what was given can be taken back");
        draft.TapPokemon("b", null); Check.Eq(2, draft.Count, "a tap that does nothing changes nothing");
        draft.TapPokemon("a", null); Check.Eq(0, draft.Count);
        draft.TapPokemon("a", null); draft.TapPokemon("b", null);
        Check.True(draft.Answer().Allocations!.Value.ToHashSet().SetEquals([new ChoiceQuantity("pokemon:a", 1), new ChoiceQuantity("pokemon:b", 1)]));
        // One Energy of one type each: the tap says everything, so it answers at once, and the last tap is the one that counts.
        var one = new ChoicePresentation("o", ChoiceKindView.Select, null, 1, 1, [], [On(a, EnergyKind.Fire, 1), On(b, EnergyKind.Water, 3)], null);
        draft = new ChoiceDraft(one, null);
        Check.True(draft.OnPokemon && draft.ResolvesOnPick);
        draft.TapPokemon("a", null); draft.TapPokemon("b", null);
        Check.Seq([new ChoiceQuantity("energy:b:Water", 1)], draft.Answer().Selected!.Value);
        // Two types on one Pokémon: the type has to be said, and a Pokémon without it does not answer.
        var typed = one with { Candidates = [On(a, EnergyKind.Fire, 1), On(a, EnergyKind.Water, 1), On(b, EnergyKind.Water, 1)] };
        draft = new ChoiceDraft(typed, null);
        Check.True(draft.AsksType && !draft.ResolvesOnPick && draft.NextType == EnergyKind.Fire);
        Check.True(draft.CanTap("a", EnergyKind.Fire) && !draft.CanTap("b", EnergyKind.Fire) && draft.CanTap("b", EnergyKind.Water));
        draft.TapPokemon("b", EnergyKind.Fire); Check.Eq(0, draft.Count);
        draft.TapPokemon("a", EnergyKind.Water); Check.True(draft.IsSelected("energy:a:Water"));
        // One each of different types (Professor Sada): a type goes to one Pokémon only and moves to the one tapped last; the next type follows.
        var each = new ChoicePresentation("e", ChoiceKindView.Distribute, null, 2, 2, [],
            [.. new[] { a, b }.SelectMany(host => new[] { EnergyKind.Fire, EnergyKind.Water }.Select(type => On(host, type, 1, "assign")))], new AllocationView(2, null, true, DistinctTypes: true));
        draft = new ChoiceDraft(each, null);
        draft.TapPokemon("a", draft.NextType);
        Check.True(draft.NextType == EnergyKind.Water && draft.IsSelected("assign:a:Fire"));
        draft.TapPokemon("a", draft.NextType); Check.Eq(2, draft.Count);
        draft.TapPokemon("b", EnergyKind.Fire);
        Check.True(draft.IsSelected("assign:b:Fire") && !draft.IsSelected("assign:a:Fire") && draft.Count == 2, "a type already given moves");
    }

    private static void CheckSupported()
    {
        ChoiceOptionPresentation O(string id) => new(id, id, null);
        var valid = new ChoicePresentation("c", ChoiceKindView.Instance, null, 1, 1, [O("a"), O("b")], [], null);
        Check.True(ChoiceDraft.IsSupported(valid));
        Check.False(ChoiceDraft.IsSupported(null));
        Check.False(ChoiceDraft.IsSupported(valid with { ContextId = " " }), "no context");
        Check.False(ChoiceDraft.IsSupported(valid with { Kind = (ChoiceKindView)99 }), "an unknown kind");
        Check.False(ChoiceDraft.IsSupported(valid with { MinCount = 2, MaxCount = 1 }), "counts out of order");
        Check.False(ChoiceDraft.IsSupported(valid with { Options = default }), "options missing");
        Check.False(ChoiceDraft.IsSupported(valid with { Options = [O("a"), O("a")] }), "a repeated option");
        var select = valid with { Kind = ChoiceKindView.Select, Options = [], Candidates = [new("x", "X", 1, null)] };
        Check.True(ChoiceDraft.IsSupported(select));
        Check.False(ChoiceDraft.IsSupported(select with { Candidates = [new("x", "X", -1, null)] }), "a negative limit");
        Check.False(ChoiceDraft.IsSupported(select with { Allocation = new AllocationView(-1) }), "a negative allocation");
    }

    private static async Task CheckOpening()
    {
        using var host = new SingleThreadHost();
        var session = await host.On(() => new ClientSession(Catalog(), startScenario: ClientScenarios.NewMatch));
        Check.Eq(ClientScenarios.NewMatch, session.Scenario, "Start deals a new match when the content carries one");
        long surface = await host.On(session.AttachSurface);
        await session.StartAsync(ClientScenarios.NewMatch);
        var model = await host.On(() => session.Project(false)!);
        var opening = model.Decision!.Opening!;
        Check.True(opening.Candidates.Length >= 1 && opening.BenchLimit >= 1, "the new match asks for an opening placement");
        var placed = await host.On(() => OpeningDraft.Of(opening, session));
        Check.True(placed.Active.Length == 0 && placed.Bench.IsEmpty, "nothing is placed yet");
        string first = opening.Candidates[0].InstanceId;
        Check.Eq(OpeningPlace.Active, placed.TapTarget(first), "the first tap fills the Active");
        var stamp = DisplayStamp.Of(model);
        await host.On(() => { session.Acknowledge(surface, stamp); return 0; });
        await session.EditOpeningAsync(stamp, placed.Move(first, OpeningPlace.Active)!);
        placed = await host.On(() => OpeningDraft.Of(opening, session));
        Check.Eq(first, placed.Active, "the session holds the placement");
        Check.True(placed.IsPlaced(first) && placed.TapTarget(first) == OpeningPlace.Hand, "a placed card goes back to the hand on a tap");
        Check.True(await host.On(() => session.CanSubmit), "an Active alone is a valid placement");
        var next = await host.On(() => DisplayStamp.Of(session.Project(false)!));
        await host.On(() => { session.Acknowledge(surface, next); return 0; });
        Check.True(await session.SubmitOpeningAsync(next), "the validated placement is sent");
        Check.True(await host.On(() => session.Project(false)!.Decision?.Opening == null || session.OpeningDraft == null), "the placement is no longer pending");
        await session.CloseAsync();

        // The moves themselves, with no session.
        var draft = new OpeningDraft(new PlaceOpeningIntent("a", ["b"]), 2);
        Check.Eq(OpeningPlace.Bench, draft.TapTarget("c"), "with an Active placed, a tap fills the Bench");
        var swapped = draft.Move("b", OpeningPlace.Active)!;
        Check.True(swapped.ActiveId == "b" && swapped.BenchIds.SequenceEqual(["a"]), "a Bench card made Active trades places with the one there");
        var full = new OpeningDraft(new PlaceOpeningIntent("a", ["b", "c"]), 2);
        Check.True(full.Move("d", OpeningPlace.Bench) == null, "a full Bench moves nothing");
        Check.Seq(["c", "b"], full.Move("b", OpeningPlace.Bench)!.BenchIds, "a Bench card dropped on the Bench moves to its end");
        var back = full.Move("a", OpeningPlace.Hand)!;
        Check.True(back.ActiveId == "" && back.BenchIds.SequenceEqual(["b", "c"]), "the Active goes back to the hand");
        Check.True(full.Move("d", OpeningPlace.Active) is { ActiveId: "d" } fresh && fresh.BenchIds.SequenceEqual(["b", "c"]), "a card from the hand takes the Active Spot, and the one there goes back to the hand");
        Check.True(full.Move("d", OpeningPlace.Bench, 2) is { ActiveId: "a" } taken && taken.BenchIds.SequenceEqual(["b", "d"]), "or a Bench spot, also of a full Bench");
        Check.True(full.Move("a", OpeningPlace.Bench, 1) is { ActiveId: "b" } down && down.BenchIds.SequenceEqual(["a", "c"]), "the Active trades places with a Bench card");
        Check.Seq(["c", "b"], full.Move("b", OpeningPlace.Bench, 2)!.BenchIds, "two Bench cards trade places");
        var wide = new OpeningDraft(new PlaceOpeningIntent("a", ["b"]), 5);
        Check.Seq(["b", "c"], wide.Move("c", OpeningPlace.Bench, 4)!.BenchIds, "the Bench fills without gaps");
        Check.True(wide.Move("a", OpeningPlace.Bench, 3) is { ActiveId: "" } off && off.BenchIds.SequenceEqual(["b", "a"]), "the Active can leave its spot empty");
        Check.True(wide.Move("a", OpeningPlace.Active) == null && wide.Move("b", OpeningPlace.Bench, 1) == null && wide.Move("b", OpeningPlace.Bench, 3) == null && wide.Move("c", OpeningPlace.Hand) == null, "a card let go where it is does not move");
        Check.True(wide.HasRoom && !full.HasRoom && new OpeningDraft(new PlaceOpeningIntent("", ["b", "c"]), 2).HasRoom, "room for a tap");

        // The board shows what is placed.
        var board = OpeningDraft.Placed(model, new PlaceOpeningIntent(first, []));
        Check.True(board.Player.Active.Pokemon?.InstanceId == first && board.Player.Active.Pokemon.MaxHp > 0 && board.Hand.Cards.All(c => c.InstanceId != first)
            && board.Hand.Cards.Length == model.Hand.Cards.Length - 1 && board.Player.HandCount == model.Player.HandCount - 1 && DisplayStamp.Of(board) == DisplayStamp.Of(model), "a placed card is on its spot and not in the hand, on the same publication");
        Check.True(ReferenceEquals(model, OpeningDraft.Placed(model, null)) && ReferenceEquals(model, OpeningDraft.Placed(model, new PlaceOpeningIntent("", []))), "nothing placed: the board as it is");
        Check.True(new OpeningDraft(null, 3) is { Active: "", Bench.IsEmpty: true }, "no draft, nothing placed");
    }

    private static void CheckSettings()
    {
        string folder = Path.Combine(Path.GetTempPath(), "pocket-client-core-" + Guid.NewGuid().ToString("N"));
        string? previous = ClientStorage.Folder;
        ClientStorage.Folder = folder;
        try
        {
            Check.Eq(new ClientSettings(), SettingsStore.Load(), "no file: English at Standard text");
            Check.True(!new ClientSettings().Spanish && new ClientSettings().TextScale == ClientSettings.StandardText);
            SettingsStore.Save(new ClientSettings(Spanish: true, TextScale: ClientSettings.LargeText));
            Check.Eq(new ClientSettings(true, ClientSettings.LargeText), SettingsStore.Load(), "settings round-trip");
            NewMatchPreferences.Save(new NewMatchPicks("deck-a", null, true, "pocket-v4", "hard"));
            Check.Eq(folder, NewMatchPreferences.Folder, "the New match picks share the settings' folder");
            Check.True(File.Exists(Path.Combine(folder, "settings.json")) && File.Exists(Path.Combine(folder, "new-match.json")), "two files side by side");
            Check.Eq(new ClientSettings(true, ClientSettings.LargeText), SettingsStore.Load(), "saving the picks leaves the settings alone");
            Check.Eq(new NewMatchPicks("deck-a", null, true, "pocket-v4", "hard"), NewMatchPreferences.Load());
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{ not json");
            Check.Eq(new ClientSettings(), SettingsStore.Load(), "a corrupt file reads as the defaults");
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "spanish": true, "textScale": 7 }""");
            Check.Eq(new ClientSettings(true, ClientSettings.StandardText), SettingsStore.Load(), "a text size Settings does not offer reads as Standard");
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "motion": "wild", "animationPace": 40 }""");
            Check.Eq(new ClientSettings(), SettingsStore.Load(), "motion and a speed Settings does not offer read as the defaults");
            foreach (string? motion in new[] { null, ClientSettings.FullMotion, ClientSettings.ReducedMotion })
                foreach (double pace in new[] { ClientSettings.FastPace, ClientSettings.NormalPace, ClientSettings.SlowPace })
                {
                    var chosen = new ClientSettings(true, ClientSettings.LargeText) { Motion = motion, AnimationPace = pace };
                    SettingsStore.Save(chosen);
                    Check.Eq(chosen, SettingsStore.Load(), "motion and speed round-trip");
                }
            Check.True(new ClientSettings().Reduces(device: true) && !new ClientSettings().Reduces(device: false), "until the player chooses, the device decides");
            Check.True(!new ClientSettings { Motion = ClientSettings.FullMotion }.Reduces(device: true) && new ClientSettings { Motion = ClientSettings.ReducedMotion }.Reduces(device: false), "then the player does");
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "spanish": true, "future": 1 }""");
            Check.Eq(new ClientSettings(true), SettingsStore.Load(), "a newer file's extra fields are ignored");
        }
        finally
        {
            ClientStorage.Folder = previous;
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    private static void CheckHistoryFile() => InScratchFolder(folder =>
    {
        string file = Path.Combine(folder, "match-history.json");
        static PastResult Match(int n, MatchOutcome outcome = MatchOutcome.Win, EndReason? reason = EndReason.Points) =>
            new(new DateTimeOffset(2026, 12, 23, 14, 22, 0, TimeSpan.Zero).AddHours(n), new(outcome, reason, n, new("Fire é", 3, 2, 240), new(null, 1, 1, 90)) { Level = n % 2 == 0 ? "hard" : null });
        Check.True(ResultHistory.OnDevice().Load().IsEmpty, "no file: no results");
        ResultHistory.OnDevice().Clear();
        // Every outcome and reason, as one run writes it and the next reads it.
        var all = Enum.GetValues<MatchOutcome>().SelectMany(o => Enum.GetValues<EndReason>().Cast<EndReason?>().Append(null).Select(r => (o, r))).Select((x, i) => Match(i, x.o, x.r)).ToList();
        var first = ResultHistory.OnDevice();
        foreach (var result in all) first.Add(result);
        Check.Seq(Enumerable.Reverse(all), ResultHistory.OnDevice().Load(), "after a restart");
        Check.Seq(["match-history.json"], Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!), "nothing else is left behind");
        for (int n = 1; n <= ResultHistory.Limit + 5; n++) first.Add(Match(1000 + n));
        var kept = ResultHistory.OnDevice().Load();
        Check.Eq((ResultHistory.Limit, 1105, 1006), (kept.Length, kept[0].Summary.Turns, kept[^1].Summary.Turns), "the oldest go");

        string whole = File.ReadAllText(file);
        foreach (string damaged in new[] { "", "{ not json", whole[..(whole.Length / 2)], "null", "[]", "7", """{ "results": 3 }""", """{ "results": [ { "turns": "many" } ] }""", "\0\0\0\0" })
        {
            File.WriteAllText(file, damaged);
            Check.True(ResultHistory.OnDevice().Load().IsEmpty, "a damaged file gives an empty list: " + damaged[..Math.Min(30, damaged.Length)]);
        }
        ResultHistory.OnDevice().Add(Match(7));
        Check.Seq([Match(7)], ResultHistory.OnDevice().Load(), "a damaged file takes new results");
        File.WriteAllText(file, """
            { "version": 9, "results": [ null, {}, { "outcome": "tie", "you": {}, "opponent": {} },
              { "ended": "2026-12-23T14:22:00+00:00", "outcome": "loss", "reason": "a later rule", "turns": 4, "you": { "deck": "Gone", "points": 1 }, "opponent": { "points": 3 }, "more": 1 } ] }
            """);
        Check.Seq([new PastResult(new(2026, 12, 23, 14, 22, 0, TimeSpan.Zero), new(MatchOutcome.Loss, null, 4, new("Gone", 1, 0, 0), new(null, 3, 0, 0)))], ResultHistory.OnDevice().Load(),
            "entries that make no sense are left out, and a reason this version does not know");
        ResultHistory.OnDevice().Clear();
        Check.True(ResultHistory.OnDevice().Load().IsEmpty && !File.Exists(file), "cleared");

        // A file that cannot be opened (here a folder has its name) is no crash and is not replaced.
        Directory.CreateDirectory(file);
        ResultHistory.OnDevice().Add(Match(1)); ResultHistory.OnDevice().Clear();
        Check.True(ResultHistory.OnDevice().Load().IsEmpty && Directory.Exists(file));

        var memory = ResultHistory.InMemory();
        memory.Add(Match(1)); memory.Add(Match(2));
        Check.Seq([Match(2), Match(1)], memory.Load()); Check.True(ResultHistory.InMemory().Load().IsEmpty, "a history in memory is its own");
        memory.Clear(); Check.True(memory.Load().IsEmpty);
    });

    private static async Task CheckHistoryOfSession()
    {
        using var host = new SingleThreadHost();
        long seed = 1;
        var session = await host.On(() => new ClientSession(Catalog(), nextSeed: () => seed++) { AiPacing = TimeSpan.Zero });
        await host.On(session.AttachSurface);
        var decks = session.Decks.Where(d => d.IsPlayableUnder(session.DefaultRulesetId)).Take(2).ToArray();
        await session.StartNewMatchAsync(decks[0].Id, decks[1].Id);
        Check.True(session.History.Load().IsEmpty, "a match in progress is not history");
        var before = DateTimeOffset.UtcNow;
        await session.ConcedeAsync();
        var kept = session.History.Load().Single();
        Check.Eq((MatchOutcome.Loss, EndReason.Concede), (kept.Summary.Outcome, kept.Summary.Reason!.Value));
        Check.Eq((decks[0].DisplayName, decks[1].DisplayName), (kept.Summary.You.Deck!, kept.Summary.Opponent.Deck!), "the decks by name");
        Check.True(kept.Ended >= before && kept.Ended <= DateTimeOffset.UtcNow, "when it ended");
        Check.True(await host.On(() => session.Summarize(session.Project(true)!)) == kept.Summary, "what the results view shows");
        await host.On(() => { session.Suspend(1); return 0; }); await session.ResumeAsync(1);
        Check.Eq(1, session.History.Load().Length, "published again, it is not kept again");
        await session.StartAsync(ClientScenarios.Default); await session.ConcedeAsync();
        Check.True(await host.On(() => session.Project(false)!.Result != null), "the prepared match ended");
        Check.Eq(1, session.History.Load().Length, "a prepared match is left out");
        await session.StartNewMatchAsync(decks[1].Id, decks[0].Id); await session.ConcedeAsync();
        Check.Seq([decks[1].DisplayName, decks[0].DisplayName], session.History.Load().Select(r => r.Summary.You.Deck!), "the next match goes on top");
        await session.CloseAsync();
    }

    /// <summary>A chain of card motion is longer than the display watchdog (Milestone 7 A3): both the watchdog and the opponent's next step allow for the time it said it takes.</summary>
    private static async Task CheckUnderway()
    {
        using var host = new SingleThreadHost();
        var clock = new ManualClock();
        var session = await host.On(() => new ClientSession(Catalog(), clock, nextSeed: () => 1));
        long surface = await host.On(session.AttachSurface);
        await session.StartAsync(ClientScenarios.Default);
        // The longest chain there may be, at the slowest speed.
        var chain = TimeSpan.FromMilliseconds(MotionWatch.Styles.Value.AtPace(1.5).LongestAttack);
        async Task<bool> Fires(TimeSpan after) { clock.Advance(after); return await host.On(session.CheckWatchdog); }
        await host.On(() => { session.Underway(chain); return 0; });
        Check.False(await Fires(chain + TimeSpan.FromSeconds(2.9)), "nothing is wrong while the cards are on their way");
        Check.True(await Fires(TimeSpan.FromSeconds(.2)), "a surface that never gets there is noticed all the same");
        await host.On(() => { session.Underway(chain); session.Underway(TimeSpan.Zero); return 0; });
        Check.True(await Fires(TimeSpan.FromSeconds(3.1)), "a motion that ended early is not waited for");

        // The opponent waits for the board, longer than the watchdog when it has to, and goes on the moment it is there.
        await host.On(() => { session.Underway(TimeSpan.FromSeconds(30)); return 0; });
        var seen = await host.On(() => session.Controller.ViewSeen!());
        await Task.Delay(3300);
        Check.False(seen.IsCompleted, "the opponent's next step waits for the chain");
        await host.On(() => { session.Acknowledge(surface, session.CurrentStamp!.Value); return 0; });
        Check.True(await seen.WaitAsync(TimeSpan.FromSeconds(5)), "and follows it");
        await session.CloseAsync();
    }
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private static void InScratchFolder(Action<string> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "pocket-client-core-" + Guid.NewGuid().ToString("N"));
        string? previous = ClientStorage.Folder;
        ClientStorage.Folder = folder;
        try { check(folder); }
        finally
        {
            ClientStorage.Folder = previous;
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    private static PreparedMatchCatalog? _catalog;
    /// <summary>The packaged content as the client loads it: every card set, ruleset, prepared match and deck.</summary>
    internal static PreparedMatchCatalog Catalog()
    {
        if (_catalog != null) return _catalog;
        string root = World.RepoRoot(), cards = Path.Combine(root, "data/cards");
        var sets = Directory.GetFiles(cards, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(cards, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
        var rules = Directory.GetFiles(Path.Combine(root, "data/rulesets"), "*.json").OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
        var matches = Directory.GetFiles(Path.Combine(root, "data/client-fixtures"), "*.pocketmatch")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal);
        var decks = Directory.GetFiles(Path.Combine(root, "data/decks"), "*.json")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal);
        return _catalog = PreparedMatchCatalog.Load(sets, rules, null, matches, decks: decks, levelsJson: File.ReadAllText(Path.Combine(root, "data/ai/levels.json")));
    }

    private static void Complete(Task task) => task.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();

    /// <summary>A single-threaded synchronization context like a UI thread's: the controller and the session live on it.</summary>
    internal sealed class SingleThreadHost : IDisposable
    {
        private sealed class HostContext(BlockingCollection<Action> queue) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback callback, object? state) => queue.Add(() => callback(state));
        }
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;
        private readonly ControllerExecutionContext _execution;
        public SingleThreadHost()
        {
            var ready = new TaskCompletionSource<ControllerExecutionContext>(TaskCreationOptions.RunContinuationsAsynchronously);
            _thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new HostContext(_queue));
                ready.SetResult(ControllerExecutionContext.CaptureCurrent());
                foreach (var action in _queue.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "Client core host" };
            _thread.Start();
            _execution = ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        public Task<T> On<T>(Func<T> read) => _execution.InvokeAsync(() => Task.FromResult(read()));
        public void Dispose()
        {
            _queue.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(5))) throw new Exception("Client core host did not drain");
            _queue.Dispose();
        }
    }
}
