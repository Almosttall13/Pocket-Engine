using System.Runtime.CompilerServices;
using Avalonia.Threading;
using PocketEngine.App;
using PocketEngine.Lan;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>Where playing with someone nearby is.</summary>
internal enum LanStage
{
    /// <summary>Nothing is open, or the match is on the table.</summary>
    Idle,
    /// <summary>This device hosts and waits for someone to ask.</summary>
    Hosting,
    /// <summary>Someone asks to play: <see cref="LanPlay.Other"/>.</summary>
    Asked,
    /// <summary>The host is being looked for.</summary>
    Looking,
    /// <summary>The host's player is being asked.</summary>
    Asking,
    /// <summary>The match is over and this player wants another one, which waits for the other player.</summary>
    Again,
    /// <summary>The cards are being dealt.</summary>
    Dealing,
}

/// <summary>
/// Playing with someone on the same network (Milestone 11 N3 and N4): this device hosts or joins a match and sits down at it, and at another one after it. A connection that is
/// lost comes back by itself; this says that it is away, and ends the match when the player has waited long enough. The sheet for it
/// (<see cref="NearbySheet"/>) only shows this and asks for things. There is one for a session, so it outlives an Android activity as the session does. Everything here
/// happens on the UI thread. Nothing is open before a player hosts or joins, and everything is closed when their table shows another match.
/// </summary>
internal sealed class LanPlay
{
    public const string LostCode = LanConnection.LostCode;
    private static readonly ConditionalWeakTable<ClientSession, LanPlay> All = [];
    /// <summary>The session's, once it has played with someone nearby.</summary>
    public static LanPlay? Of(ClientSession session) => All.TryGetValue(session, out var play) ? play : null;
    public static LanPlay For(ClientSession session, PreparedMatchCatalog catalog) => All.GetValue(session, s => new(s, catalog));
    /// <summary>Whether a scanned or typed text names a match.</summary>
    public static bool IsCode(string text) => !LanCode.ReadAll(text).IsEmpty;
    public static int NameLength => LanPlayer.NameLength;
    public static string CleanName(string? name) => LanPlayer.CleanName(name);

    /// <summary>Starts to listen; the checks stay on their own computer.</summary>
    internal static Func<PreparedMatchCatalog, string, string, LanHost> Open { get; set; } = (catalog, name, rulesetId) => LanHost.Open(catalog, name, rulesetId);
    /// <summary>Starts to look for matches; the checks look on their own computer.</summary>
    internal static Func<LanSearch> Search { get; set; } = LanSearch.Start;

    private readonly ClientSession _session;
    private readonly PreparedMatchCatalog _catalog;
    private LanHost? _host;
    /// <summary>The host of the last match joined, for another one.</summary>
    private LanJoined? _joined;
    private SessionId? _match;
    /// <summary>The match this device hosted and its player ended while the guest was away. The guest is told if they come back while it is still on the table.</summary>
    private SessionId? _endedMatch;
    private bool _wants, _sitting;
    private string _deck = "", _name = "";
    /// <summary>What is being waited for. Cancelled when the player no longer wants it.</summary>
    private CancellationTokenSource _waiting = new();
    private bool _screenOn, _hears;
    /// <summary>Looks at a lost connection when <see cref="Patience"/> is over.</summary>
    private DispatcherTimer? _patience;

    private LanPlay(ClientSession session, PreparedMatchCatalog catalog)
    {
        _session = session; _catalog = catalog;
        session.Changed += TableChanged;
    }

    public LanStage Stage { get; private set; }
    /// <summary>The other player's name, once it is known.</summary>
    public string Other { get; private set; } = "";
    /// <summary>The string that says what went wrong last, or null.</summary>
    public string? Problem { get; private set; }
    /// <summary>The code to type on the other device, and the text of the QR code, while this one hosts.</summary>
    public string Code { get; private set; } = "";
    public string QrText { get; private set; } = "";
    /// <summary>The match on the table is one with someone nearby, who is still there for all this device knows.</summary>
    public bool Playing => _match != null;
    /// <summary>The connection to the other player is lost, and the match on the table waits for it to come back.</summary>
    public bool Away => Playing && Line?.Away != null;
    /// <summary>The other player has been away for so long that this one may end the match without a winner.</summary>
    public bool MayEnd => Playing && Line?.Away >= Patience;
    /// <summary>How long that is (owner decision 2). The checks do not wait for it.</summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromMinutes(2);
    private LanLine? Line => _host != null ? _host.Line : _joined?.Line;
    /// <summary>The match whose other player has left, so that there is no other one with them.</summary>
    public SessionId? Left { get; private set; }
    /// <summary>An invitation or a question is open, so its sheet belongs on screen.</summary>
    public bool Inviting => Stage != LanStage.Idle;
    /// <summary>The match is over and the other player waits for another one.</summary>
    public bool Wanted => Playing && Stage == LanStage.Idle && (_host?.Visitor is { Returning: true } || _joined?.Seat.HostWaits == true);
    /// <summary>Something above changed.</summary>
    public event Action? Changed;

    private void Set(LanStage stage, string? problem = null)
    {
        Stage = stage; Problem = problem;
        if (stage != LanStage.Idle) StopLooking();
        KeepScreenOn(); HearNetwork();
        Changed?.Invoke();
    }
    public void ClearProblem() => Problem = null;
    /// <summary>Something outside went wrong, such as the camera.</summary>
    public void Fail(string key) { if (Stage == LanStage.Idle) Set(LanStage.Idle, key); }

    /// <summary>The screen stays on while someone is waited for and while a match goes on, not once its result is there.</summary>
    private void KeepScreenOn()
    {
        bool on = Inviting || Playing && _session.Controller.HasActiveMatch;
        if (on != _screenOn) ClientHost.KeepScreenOn?.Invoke(_screenOn = on);
        if (Playing && _session.Controller is { HasActiveMatch: false, Presentation.Result: not null }) ReportTimes();
    }

    /// <summary>Guests who look for a match are heard while this device waits for one.</summary>
    private void HearNetwork()
    {
        bool on = Stage is LanStage.Hosting or LanStage.Asked;
        if (on != _hears) ClientHost.HearNetwork?.Invoke(_hears = on);
    }

    /// <summary>A deck as its file's text, which is how it is sent.</summary>
    private string Text(string deckId) => _catalog.WriteSavedDeck("deck", _session.DeckContents(deckId) ?? throw new ArgumentException("Unknown deck '" + deckId + "'.", nameof(deckId)));

    private CancellationToken Begin() { _waiting.Cancel(); _waiting = new(); return _waiting.Token; }

    // ---- Hosting ----

    public void Host(string name, string deckId, string rulesetId)
    {
        if (Stage != LanStage.Idle) return;
        LeaveMatch();
        (_name, _deck) = (name, Text(deckId));
        LanHost host;
        try { host = Open(_catalog, name, rulesetId); }
        catch (IOException error) { Console.WriteLine("Playing nearby: " + error); Set(LanStage.Idle, "nearby-problem-host"); return; }
        _host = host;
        if (host is not { Code: { } code, QrText: { } qrText }) { CloseHost(); Set(LanStage.Idle, "nearby-problem-network"); return; }
        (Code, QrText) = (code, qrText);
        Begin();
        host.Changed += () => Dispatcher.UIThread.Post(() => { if (_host == host) HostChanged(host); });
        Set(LanStage.Hosting);
        HostChanged(host);
    }

    private void HostChanged(LanHost host)
    {
        LineChanged();
        if (_endedMatch != null) return;
        var visitor = host.Visitor;
        if (Playing && Stage is LanStage.Idle or LanStage.Again && visitor == null && !host.GuestHere) { OtherLeft(); return; }
        if (visitor != null) Other = Playing ? Other : visitor.Name;
        switch (Stage)
        {
            case LanStage.Hosting when visitor != null: Set(LanStage.Asked); break;
            case LanStage.Asked when visitor == null: Set(LanStage.Hosting, "nearby-problem-left"); break;
            case LanStage.Asked: Changed?.Invoke(); break; // someone else asks now
            case LanStage.Again when visitor is { Returning: true }: _ = AcceptAsync(); break;
            case LanStage.Idle: Changed?.Invoke(); break;
        }
    }

    /// <summary>Lets the visitor in, and sits down at the match with them.</summary>
    public async Task AcceptAsync()
    {
        if (_host is not { } host || Stage is not (LanStage.Asked or LanStage.Again)) return;
        bool again = Stage == LanStage.Again;
        var wanted = _waiting.Token;
        Set(LanStage.Dealing);
        ISharedSeat? seat = null; string problem = "nearby-problem-left";
        try { string deck = _deck; seat = await Task.Run(() => host.AcceptAsync(deck)); }
        catch (Exception error) { ClientErrors.Report("nearby", error); problem = "nearby-problem-failed"; }
        if (wanted.IsCancellationRequested) { if (seat != null) await seat.DisposeAsync(); return; }
        if (seat != null) { await SitAsync(seat, wanted); return; }
        // Whoever asked has gone. After a match there is nobody else to wait for.
        if (again) { _wants = false; Set(LanStage.Idle, problem); HostChanged(host); }
        else { Set(LanStage.Hosting, problem); HostChanged(host); }
    }

    public void Decline()
    {
        if (Stage != LanStage.Asked || _host is not { } host) return;
        Set(LanStage.Hosting);
        _ = Task.Run(host.DeclineAsync);
    }

    // ---- Looking for matches nearby ----

    private LanSearch? _search;
    /// <summary>The matches that wait for a guest on this network, while <see cref="Look"/> is on: the host's name, and what <see cref="JoinAsync"/> takes.</summary>
    public IReadOnlyList<(string Host, string Code)> Found { get; private set; } = [];
    /// <summary><see cref="Found"/> changed. Apart from <see cref="Changed"/>, which draws the whole sheet again and would take the keyboard from a player who types a code.</summary>
    public event Action? FoundChanged;

    /// <summary>Looks for matches until something else is done here or <see cref="StopLooking"/>.</summary>
    public void Look()
    {
        if (_search != null || Stage != LanStage.Idle || _session.Closing) return;
        var search = _search = Search();
        void Show() => Dispatcher.UIThread.Post(() =>
        {
            if (_search != search) return;
            Found = [.. search.Matches.Select(match => (match.HostName, match.Code))];
            FoundChanged?.Invoke();
        });
        search.Changed += Show;
        Show(); // one may have answered already
    }

    public void StopLooking()
    {
        if (_search is not { } search) return;
        _search = null; Found = [];
        _ = Task.Run(async () => { try { await search.DisposeAsync(); } catch (Exception error) { ClientErrors.Report("nearby", error); } });
    }

    // ---- Joining ----

    /// <param name="code">What was typed or scanned, or the one of a match in <see cref="Found"/>.</param>
    /// <param name="found">It was in the list a moment ago: if nobody answers, the host has left, and there is no code to check.</param>
    public Task JoinAsync(string code, string name, string deckId, bool found = false)
    {
        if (Stage != LanStage.Idle) return Task.CompletedTask;
        if (!IsCode(code)) { Set(LanStage.Idle, "nearby-problem-code"); return Task.CompletedTask; }
        LeaveMatch();
        (_name, _deck) = (name, Text(deckId));
        return AskAsync(code, null, LanStage.Looking, found);
    }

    private async Task AskAsync(string code, string? key, LanStage stage, bool found = false)
    {
        var wanted = Begin();
        Set(stage);
        void Asked(string host) => Dispatcher.UIThread.Post(() =>
        {
            if (wanted.IsCancellationRequested || Stage != LanStage.Looking) return;
            Other = host; Set(LanStage.Asking);
        });
        LanJoined? joined = null; string problem = "nearby-problem-failed";
        try
        {
            var (name, deck) = (_name, _deck);
            joined = await Task.Run(() => LanGuest.JoinAsync(LanCode.ReadAll(code), new(name, deck, _catalog.ContentIdentities()), key, Asked, wanted));
        }
        catch (OperationCanceledException) { return; }
        // Someone who was there a moment ago and does not answer any more has left.
        catch (JoinException error) { problem = "nearby-problem-" + ((key != null || found) && error.Problem == JoinProblem.NoAnswer ? JoinProblem.Left : error.Problem).ToString().ToLowerInvariant(); }
        catch (Exception error) { ClientErrors.Report("nearby", error); }
        if (wanted.IsCancellationRequested) { if (joined != null) await joined.Seat.DisposeAsync(); return; }
        if (joined == null)
        {
            _wants = false;
            if (key != null && problem is "nearby-problem-left" or "nearby-problem-nomatch") OtherLeft(); else Set(LanStage.Idle, problem);
            return;
        }
        Other = joined.HostName;
        Set(LanStage.Dealing);
        _joined = joined;
        joined.Line.Changed += () => Dispatcher.UIThread.Post(() => { if (_joined == joined) LineChanged(); });
        joined.Seat.HostWaitsChanged += () => Dispatcher.UIThread.Post(() => { if (_joined == joined) Changed?.Invoke(); });
        await SitAsync(joined.Seat, wanted);
    }

    // ---- At the table ----

    private async Task SitAsync(ISharedSeat seat, CancellationToken wanted)
    {
        _sitting = true;
        bool sat = false;
        try
        {
            // The table takes no other match while it is still busy with the one on it.
            while (_session.Busy && !wanted.IsCancellationRequested && !_session.Closing) await Task.Delay(50, CancellationToken.None);
            if (!wanted.IsCancellationRequested && !_session.Closing) await _session.JoinAsync(seat);
            sat = _session.CurrentStamp?.Scope.SessionId == seat.SessionId;
        }
        catch (Exception error) { ClientErrors.Report("nearby", error); }
        finally { _sitting = false; }
        if (sat)
        {
            _match = seat.SessionId; _wants = false;
            Other = _session.Controller.Presentation?.Opponent.PlayerId ?? Other;
            Set(LanStage.Idle);
            return;
        }
        await seat.DisposeAsync();
        if (wanted.IsCancellationRequested) return;
        LeaveMatch();
        Set(LanStage.Idle, "nearby-problem-failed");
    }

    /// <summary>The match is over and this player wants another one, with this deck: it is dealt once the other player wants one too.</summary>
    public Task AgainAsync(string deckId)
    {
        if (!Playing || Stage != LanStage.Idle || _wants) return Task.CompletedTask;
        _deck = Text(deckId); _wants = true;
        if (_joined is { } joined) return AskAsync(LanCode.Write(joined.Host), joined.Key, LanStage.Again);
        if (_host is not { } host) return Task.CompletedTask;
        Begin();
        Set(LanStage.Again);
        _ = Task.Run(() => host.WishAsync(true));
        HostChanged(host);
        return Task.CompletedTask;
    }

    /// <summary>The player no longer waits: an invitation ends, and so does wanting another match. A match on the table goes on.</summary>
    public void Cancel()
    {
        Problem = null;
        StopLooking();
        if (Stage == LanStage.Idle) return;
        _waiting.Cancel(); _wants = false;
        if (!Playing) CloseHost();
        else if (Stage == LanStage.Again && _host is { } host) _ = Task.Run(() => host.WishAsync(false));
        Set(LanStage.Idle);
    }

    /// <summary>The player wants no other match with this one, after the result: they can host or join again, and the other one hears that they have left.</summary>
    public void PlaySomeoneElse()
    {
        if (!Playing || Stage != LanStage.Idle || _session.Controller.HasActiveMatch) return;
        if (_joined is { } joined) _ = Task.Run(async () => await joined.Seat.HangUpAsync());
        LeaveMatch();
        Set(LanStage.Idle);
    }

    private void CloseHost()
    {
        if (_host is not { } host) return;
        _host = null; Code = QrText = "";
        _closing = Task.Run(async () => { try { await host.DisposeAsync(); } catch (Exception error) { ClientErrors.Report("nearby", error); } });
    }
    private Task _closing = Task.CompletedTask;
    /// <summary>The app is closing: waits a moment until the other player has been told, so that they do not wait for this one to come back.</summary>
    public Task LeaveAsync() { LeaveMatch(); return Task.WhenAny(_closing, Task.Delay(TimeSpan.FromSeconds(2))); }

    // ---- A lost connection (N4) ----

    private void LineChanged()
    {
        _patience?.Stop();
        if (HostLeft) { OtherLeft(); return; }
        if (Line?.Away is { } away)
        {
            _patience ??= new DispatcherTimer(DispatcherPriority.Normal);
            _patience.Tick -= OutOfPatience; _patience.Tick += OutOfPatience;
            _patience.Interval = away < Patience ? Patience - away + TimeSpan.FromMilliseconds(20) : TimeSpan.FromSeconds(1);
            if (away < Patience || !_session.Controller.HasActiveMatch) _patience.Start();
        }
        Changed?.Invoke();
    }
    /// <summary>The host has left, and this guest's table shows the result: there is no other match with them. While this player asks for one, the answer to that says so.</summary>
    private bool HostLeft => _host == null && Playing && !_sitting && Stage == LanStage.Idle && _joined is { Line.Over: true } && !_session.Controller.HasActiveMatch
        && _session.Controller.Presentation?.Result != null;
    private void OutOfPatience(object? sender, EventArgs e)
    {
        _patience!.Stop();
        if (!MayEnd) { if (Away) LineChanged(); return; }
        // After the result nobody is asked: there is nothing left to wait for but another match.
        if (!_session.Controller.HasActiveMatch) { if (Stage is LanStage.Idle or LanStage.Again) { _waiting.Cancel(); OtherLeft(); } }
        else Changed?.Invoke();
    }

    /// <summary>The player waits no longer for the other one, whose connection is lost: the match ends without a winner.</summary>
    public async Task EndAsync()
    {
        if (!MayEnd) return;
        if (_host is { } host) { _endedMatch = _match; await Task.Run(host.EndAsync); }
        else if (_joined is { } joined) await Task.Run(async () => await joined.Line.DisposeAsync());
    }

    /// <summary>The game is in front again: a phone that was locked may have lost the connection without knowing it.</summary>
    public void Awake() => Line?.Nudge();

    /// <summary>How long the moves took between the devices, once for each match, as a line for whoever measures (docs/client/roadmap/milestone-11-lan-play.md). It names nobody and no card.</summary>
    private void ReportTimes()
    {
        if (_match is not { } match || _reported == match || Line is not { } line) return;
        _reported = match;
        var (count, median, within95, longest) = (_host != null ? line.Arrivals : _joined!.Seat.Answers).Read();
        Console.WriteLine(FormattableString.Invariant($"PocketEngine.Lan {{\"Side\":\"{(_host != null ? "host" : "guest")}\",\"Measure\":\"{(_host != null ? "move-confirmed-by-guest" : "move-accepted-by-host")}\",\"Count\":{count},\"MedianMs\":{median:0.0},\"Within95Ms\":{within95:0.0},\"LongestMs\":{longest:0.0},\"ConnectionLosses\":{line.Losses}}}"));
    }
    private SessionId? _reported;

    /// <summary>The table shows another match now, or is closing: nobody is waited for any more.</summary>
    private void LeaveMatch()
    {
        ReportTimes();
        _match = _endedMatch = null; _joined = null; _wants = false;
        _patience?.Stop();
        CloseHost();
    }

    private void OtherLeft()
    {
        Left = _match;
        bool waited = Stage == LanStage.Again;
        LeaveMatch();
        Set(LanStage.Idle, waited ? "nearby-problem-left" : null);
    }

    private void TableChanged()
    {
        if (_session.Closing) StopLooking();
        if (_sitting) return;
        if (_endedMatch is { } ended && (_session.Closing || !_session.Starting && _session.CurrentStamp?.Scope.SessionId != ended)) { _endedMatch = null; CloseHost(); }
        if (_match == null) return;
        if (_session.Closing || !_session.Starting && _session.CurrentStamp is { } stamp && stamp.Scope.SessionId != _match)
        {
            _waiting.Cancel();
            LeaveMatch();
            Set(LanStage.Idle);
        }
        // The guest's side hears of a lost host from its table.
        else if (_session.Controller.LastOutcome?.Code == LostCode)
        {
            if (_endedMatch != null) { _match = null; Set(LanStage.Idle); }
            else OtherLeft();
        }
        // The result may come on screen after the word that the host has left.
        else if (HostLeft) OtherLeft();
        else KeepScreenOn();
    }
}
