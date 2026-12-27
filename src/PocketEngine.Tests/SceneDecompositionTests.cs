using System.Collections.Immutable;
using System.Reflection;
using System.Text.RegularExpressions;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using Energy = PocketEngine.Presentation.EnergyType;

namespace PocketEngine.Tests;

/// <summary>
/// The table view's split and incremental updates (Milestone 4 B4): the rule from a publication to a rebuild or an update, the render token a
/// same-publication redraw keeps, the feedback queue on a fake clock, the card comparison that keeps tiles, and the shape of the scene's sources.
/// </summary>
public static class SceneDecompositionTests
{
    /// <summary>The files of the table scene: the view, its shared context and its components.</summary>
    public static readonly string[] SceneFiles =
    [
        "BattlefieldView.cs", "TableContext.cs", "OverlayHost.cs", "TableSheets.cs", "NewMatchSheet.cs", "ResultHistorySheet.cs", "OfferActions.cs", "SidePanels.cs",
        "ChoicePresenter.cs", "ChoiceAnswers.cs", "ChoiceTrays.cs", "BoardPick.cs", "StageFit.cs", "FeedbackPresenter.cs", "ResultSheet.cs", "TableRenderer.cs", "TableInteraction.cs",
    ];

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Scene changes (B4): only the first render, another match or a replaced table rebuilds; a new stamp updates; the same stamp refreshes", CheckSceneChanges);
        yield return ("Scene changes (B4): the same publication keeps its render token; a new publication, a suspension or a revoked token ends it", CheckSameToken);
        yield return ("Feedback queue (B4): moments show once per event and expire on the clock, across redraws and a language change", CheckMoments);
        yield return ("Feedback queue (B4): coin, then reveal, then the first-turn banner, each once per match and timed by the clock", CheckBanners);
        yield return ("Feedback queue (B4): the waiting pill shows only after its delay; a newer error notice replaces an older one, which expires", CheckWaitingAndNotice);
        yield return ("Card equality (B4): copies with new arrays compare equal, any drawn change does not, and every drawn property is compared", CheckCardEquality);
        yield return ("Scene sources (B4, TD-01..03, TD-12): the view is one small file, no scene component is over 600 lines or walks the tree, and no timing is a settable static", CheckSources);
    }

    private static void CheckSceneChanges()
    {
        foreach (var publication in Enum.GetValues<PublicationChange>())
            Check.Eq(SceneChange.Rebuild, SceneChanges.Of(publication, true), publication + " on a replaced table rebuilds");
        Check.Eq(SceneChange.Rebuild, SceneChanges.Of(PublicationChange.First, false));
        Check.Eq(SceneChange.Rebuild, SceneChanges.Of(PublicationChange.NewScope, false), "another match rebuilds");
        Check.Eq(SceneChange.Publication, SceneChanges.Of(PublicationChange.NewStamp, false), "a new publication in the same match updates in place");
        Check.Eq(SceneChange.Interaction, SceneChanges.Of(PublicationChange.Same, false), "the same publication only refreshes");
    }

    private static void CheckSameToken()
    {
        var stamp = new DisplayStamp(new ViewScope(new SessionId(1), "Player 1", 1), 1, 0, new DecisionToken(new SessionId(1), 1, "Player 1"));
        var machine = new SceneStateMachine(null);
        machine.Attach(); machine.ContentLoaded();
        Check.Eq(PublicationChange.First, machine.BeginRender(stamp));
        var token = machine.Token;
        Check.Eq(PublicationChange.Same, machine.BeginRender(stamp));
        Check.True(ReferenceEquals(token, machine.Token) && token.IsLive, "the same publication keeps the token its controls captured");
        token.Revoke();
        machine.BeginRender(stamp);
        Check.True(machine.Token.IsLive && !ReferenceEquals(token, machine.Token), "a revoked token is replaced even for the same publication");
        token = machine.Token;
        Check.Eq(PublicationChange.NewStamp, machine.BeginRender(stamp with { Revision = 2 }));
        Check.False(token.IsLive, "a new publication ends the old token");
        token = machine.Token;
        var child = token.Child();
        Check.True(child.IsLive, "a child token is live while its parent is");
        machine.Suspend();
        Check.False(token.IsLive || child.IsLive, "a suspension ends the render's token and its children");
    }

    private static CardMomentPresentation Moment(int sequence) => new(sequence, CardMomentKind.Hit, "Player 1", "c" + sequence) { Amount = 30 };

    private static void CheckMoments()
    {
        var clock = new FakeClock();
        var queue = new FeedbackQueue(new FeedbackLedger(clock));
        var match = new SessionId(1);
        Check.Eq(0, queue.Moments(match, [Moment(1)], live: false).Count, "a table that is not live shows no moments");
        var shown = queue.Moments(match, [Moment(1)], live: true);
        Check.True(shown.Count == 1 && shown[0].Start == 0, "a new moment shows from now");
        clock.Advance(TimeSpan.FromMilliseconds(1000));
        var again = queue.Moments(match, [Moment(1) with { Amount = 40 }, Moment(2)], live: true);
        Check.Eq(2, again.Count);
        Check.True(again[0].Start == 0 && again[0].Moment.Amount == 40, "drawn again it keeps its start and takes the new copy");
        Check.Eq(800L, queue.MomentRemaining(again[0].Start));
        clock.Advance(TimeSpan.FromMilliseconds(800));
        var later = queue.Moments(match, [Moment(1), Moment(2)], live: true);
        Check.True(later.Count == 1 && later[0].Moment.EventSequence == 2, "the first moment's time is up; the second runs on");
        clock.Advance(TimeSpan.FromSeconds(5));
        Check.Eq(0, queue.Moments(match, [Moment(1), Moment(2)], live: true).Count, "an expired moment is never shown again");
        Check.Eq(1, queue.Moments(new SessionId(2), [Moment(1)], live: true).Count, "another match starts over");

        // Moments that card motion showed on the way (M7 A3): the board at rest goes on with what is left of them, and tells none twice.
        var third = new SessionId(3); CardMomentPresentation coins = Moment(1) with { Kind = CardMomentKind.Coins }, knockout = Moment(2) with { Kind = CardMomentKind.Knockout }, hit = Moment(5), late = Moment(3) with { Kind = CardMomentKind.Coins };
        long start = queue.Now;
        queue.Played(third, coins);
        clock.Advance(TimeSpan.FromMilliseconds(600)); queue.Played(third, knockout);
        clock.Advance(TimeSpan.FromMilliseconds(400)); queue.Played(third, late); queue.Played(third, hit);
        clock.Advance(TimeSpan.FromMilliseconds(500));
        var rest = queue.Moments(third, [coins, knockout, late, Moment(4), hit], live: true);
        Check.Seq([(1, start), (3, start + 1000), (4, start + 1500)], rest.Select(m => (m.Moment.EventSequence, m.Start)), "coins run on, a Knock Out and a hit have been played out, and what was not shown starts now");
        clock.Advance(TimeSpan.FromMilliseconds(300));
        Check.Seq([3, 4], queue.Moments(third, [coins, knockout, late, Moment(4), hit], live: true).Select(m => m.Moment.EventSequence));
    }

    private static void CheckBanners()
    {
        var clock = new FakeClock();
        var queue = new FeedbackQueue(new FeedbackLedger(clock));
        var match = new SessionId(1);
        Check.False(queue.Observe(match, live: true, setup: true, firstTurnLimits: false));
        Check.Eq(FeedbackBanner.Coin, queue.Banner(match)!.Value.Banner, "setup shows who goes first");
        clock.Advance(TimeSpan.FromMilliseconds(500));
        queue.Observe(match, live: true, setup: true, firstTurnLimits: false);
        Check.Eq(1300L, queue.Banner(match)!.Value.Remaining, "the coin banner is not restarted by another publication");
        Check.False(queue.Observe(match, live: true, setup: false, firstTurnLimits: true), "the first turn waits for the reveal");
        Check.Eq(FeedbackBanner.Reveal, queue.Banner(match)!.Value.Banner, "leaving setup reveals the boards, replacing the coin banner");
        Check.True(queue.FirstTurnPending);
        clock.Advance(TimeSpan.FromMilliseconds(1200));
        Check.True(queue.Observe(match, live: true, setup: false, firstTurnLimits: true), "the first-turn banner follows the reveal");
        Check.Eq(FeedbackBanner.FirstTurn, queue.Banner(match)!.Value.Banner);
        clock.Advance(TimeSpan.FromMilliseconds(2600));
        Check.True(queue.Banner(match) == null, "and ends on the clock");
        Check.False(queue.Observe(match, live: true, setup: false, firstTurnLimits: true), "each banner shows once per match");
        Check.True(queue.Banner(match) == null);
        Check.True(queue.Banner(new SessionId(2)) == null, "another match has no banner until its own setup");
        Check.False(new FeedbackQueue(new FeedbackLedger(clock)).Observe(match, live: false, setup: true, firstTurnLimits: false));
    }

    private static void CheckWaitingAndNotice()
    {
        var clock = new FakeClock();
        var queue = new FeedbackQueue(new FeedbackLedger(clock));
        Check.False(queue.Waiting(true), "a wait that just began does not show");
        clock.Advance(FeedbackTimings.Default.WaitingDelay - TimeSpan.FromMilliseconds(1));
        Check.False(queue.Waiting(true));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Check.True(queue.Waiting(true) && queue.WaitingShown, "after its delay the wait shows");
        queue.WaitingInterrupted();
        Check.False(queue.WaitingShown, "interrupted, it hides");
        Check.False(queue.Waiting(false), "the wait ended");
        Check.False(queue.Waiting(true), "a new wait starts its delay again");

        long first = queue.Notice();
        clock.Advance(TimeSpan.FromSeconds(3));
        Check.True(queue.NoticeLive(first));
        long second = queue.Notice();
        Check.True(!queue.NoticeLive(first) && queue.NoticeLive(second), "a newer notice replaces the older one");
        Check.Eq(8000L, queue.NoticeRemaining, "and starts its own time");
        clock.Advance(TimeSpan.FromSeconds(8));
        Check.False(queue.NoticeLive(second), "the notice expires");
    }

    private static void CheckCardEquality()
    {
        var face = new CardFacePresentation("Pika", "Pokemon", "Basic", 70, [Energy.Lightning], null, Energy.Fighting, 1,
            [new CardRowPresentation("a1", "Zap", "Does 20.", [Energy.Lightning], 20)], [], "", [], 1);
        var card = new CardPresentation("c1", "pika", "Pika", "art", "A mouse.", 70, 10, [Energy.Lightning], [], [], []) { Face = face };
        var copy = card with
        {
            AttachedEnergy = [.. card.AttachedEnergy],
            Face = face with { Types = [.. face.Types], Attacks = [.. face.Attacks.Select(a => a with { Cost = [.. a.Cost] })] },
        };
        Check.False(card == copy, "records compare arrays by reference (the reason for CardEquality)");
        Check.True(CardEquality.Same(card, copy), "copies with new arrays draw the same");
        Check.False(CardEquality.Same(card, card with { Damage = 20 }), "damage changes the tile");
        Check.False(CardEquality.Same(card, card with { AttachedEnergy = [Energy.Lightning, Energy.Colorless] }), "energy changes the tile");
        Check.False(CardEquality.Same(card, card with { Face = face with { Attacks = [face.Attacks[0] with { EffectiveDamage = 40 }] } }), "an attack row changes the tile");
        Check.True(CardEquality.Same((CardPresentation?)null, null) && !CardEquality.Same(card, null));

        // Every stored property is compared (computed ones follow from them): a property added to these records must be added to CardEquality too.
        string source = File.ReadAllText(Path.Combine(World.RepoRoot(), "src/PocketEngine.Client.Core/CardEquality.cs"));
        foreach (var type in new[] { typeof(CardPresentation), typeof(CardFacePresentation), typeof(CardRowPresentation) })
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.Name is "EqualityContract" || !property.CanWrite || (type == typeof(CardPresentation) && property.Name == "DescriptionMessage")) continue;
                Check.True(Regex.IsMatch(source, $@"\ba\.{property.Name}\b"), $"CardEquality compares {type.Name}.{property.Name}");
            }
    }

    private static void CheckSources()
    {
        string scene = Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia");
        Check.Eq(1, Directory.GetFiles(scene, "BattlefieldView*.cs").Length, "the view has no partial files");
        string view = File.ReadAllText(Path.Combine(scene, "BattlefieldView.cs"));
        Check.False(Regex.IsMatch(view, @"\bpartial\s+class\b"), "the view is not a partial class");
        int lines = view.Split('\n').Length;
        Check.True(lines <= 400, $"the view is at most about 400 lines (it is {lines})");
        foreach (string name in SceneFiles)
        {
            string path = Path.Combine(scene, name);
            Check.True(File.Exists(path), name + " exists");
            string text = File.ReadAllText(path);
            Check.False(Regex.IsMatch(text, @"\b(GetVisualDescendants|GetLogicalDescendants|ClientPerf\.Walk)\b"), name + " walks the control tree");
        }
        // Every file but the card renderer, so a new component is held to the limit without being listed.
        foreach (string file in Directory.GetFiles(scene, "*.cs"))
        {
            string name = Path.GetFileName(file);
            if (name is "PrintedCard.cs" or "CardFace.cs" or "CardParts.cs") continue;
            int length = File.ReadAllText(file).Split('\n').Length;
            Check.True(length <= 601, $"{name} is at most 600 lines, the milestones' exit target for a scene component (it is {length})");
        }
        var settable = new Regex(@"static\s+TimeSpan\s+\w+\s*\{\s*get;\s*(?:internal\s+|private\s+)?set;");
        foreach (string file in Directory.GetFiles(scene, "*.cs"))
            Check.False(settable.IsMatch(File.ReadAllText(file)), Path.GetFileName(file) + " keeps a settable static timing (feedback timings live on the host)");
    }

    private sealed class FakeClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }
}
