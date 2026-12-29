using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using PocketEngine.App;

namespace PocketEngine.Lan;

/// <summary>Someone who asks to play. <paramref name="Returning"/> says that it is the guest of the last match, for another one.</summary>
public sealed record LanVisitor(string Name, bool Returning);

/// <summary>
/// The host's side of playing over the local network: it listens from when it is opened until it is disposed, turns away who cannot play (another version, a deck the rules
/// do not allow, a second guest), and deals a match when the host's player lets the visitor in. One visitor is asked about at a time. After the first match only its guest
/// can come back. When the guest's connection is lost in the middle of a match, the match stops.
/// </summary>
public sealed class LanHost : IAsyncDisposable
{
    /// <summary>Someone at the door: they were told that the host's player is being asked.</summary>
    private sealed class Knock(Stream connection, string name, string key, bool returning, SavedDeck deck) : IAsyncDisposable
    {
        private readonly CancellationTokenSource _answered = new();
        private readonly TaskCompletionSource _told = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task<bool> _gone = Task.FromResult(false);
        public Stream Connection => connection;
        public string Name => name;
        public string Key => key;
        public bool Returning => returning;
        public SavedDeck Deck => deck;

        /// <summary>Completes when the visitor leaves (true) or is answered (false). A visitor has nothing to say meanwhile, so whatever arrives ends the visit too.</summary>
        public Task<bool> WatchAsync() => _gone = WatchCoreAsync();
        private async Task<bool> WatchCoreAsync()
        {
            // One byte, not none: whether a read of nothing waits is up to the kind of stream. A byte is speaking out of turn, and none is the end of the connection.
            try { await connection.ReadAsync(new byte[1], _answered.Token).ConfigureAwait(false); return true; }
            catch (OperationCanceledException) { return false; }
            catch (Exception error) when (error is IOException or ObjectDisposedException) { return true; }
        }
        /// <summary>The visitor has been told that the host's player is asked, or cannot be: only then may they hear the answer.</summary>
        public void Told() => _told.TrySetResult();
        /// <summary>Stops watching; false when the visitor has left.</summary>
        public async Task<bool> AnswerAsync() { await _told.Task.ConfigureAwait(false); await _answered.CancelAsync().ConfigureAwait(false); return !await _gone.ConfigureAwait(false); }
        public async ValueTask DisposeAsync() { await AnswerAsync().ConfigureAwait(false); await connection.DisposeAsync().ConfigureAwait(false); }
    }

    private sealed record Game(SharedMatch Match, SeatHost Guest);

    /// <summary>How many connections may be saying who they are at the same time.</summary>
    private const int MostGreetings = 8;
    internal static readonly TimeSpan GreetingTime = TimeSpan.FromSeconds(10);

    private readonly PreparedMatchCatalog _catalog;
    private readonly string _name, _rulesetId;
    private readonly LanListener _listener;
    /// <summary>Tells guests who look for a match about this one.</summary>
    private readonly LanAnswers? _answers;
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _listening;
    private readonly object _gate = new();
    private Knock? _knock;
    private Game? _game;
    private string? _guestKey;
    private bool _dealing, _closed;
    private int _greetings;

    private LanHost(PreparedMatchCatalog catalog, string name, string rulesetId, LanListener listener, IPAddress address, ImmutableArray<IPAddress> addresses)
    {
        var ends = addresses.Select(own => new IPEndPoint(own, listener.Port)).ToArray();
        if (ends.Length > 0) (Code, QrText) = (LanCode.Write(ends[0]), LanCode.WriteAll(ends));
        _catalog = catalog; _name = name; _rulesetId = rulesetId; _listener = listener;
        _listening = Task.Run(ListenAsync);
        _answers = LanAnswers.Open(address, listener.Port, name, () => Free);
    }

    /// <summary>Starts to listen, on the first free one of <see cref="LanCode.Ports"/>. Throws <see cref="IOException"/> when there is none.</summary>
    /// <param name="address">All of the device's addresses by default.</param>
    public static LanHost Open(PreparedMatchCatalog catalog, string name, string? rulesetId = null, IPAddress? address = null)
    {
        for (int i = 0; ; i++)
            try { return new(catalog, name, rulesetId ?? catalog.DefaultRulesetId, new LanListener(address ?? IPAddress.Any, LanCode.Ports[i]), address ?? IPAddress.Any, address == null ? LanNetwork.Addresses() : [address]); }
            catch (SocketException) when (i < LanCode.Ports.Length - 1) { /* The next one may be free. */ }
            catch (SocketException error) { throw new IOException("This device cannot listen for another one.", error); }
    }

    public int Port => _listener.Port;
    /// <summary>What a guest types and scans; null when this device is on no network, so that nobody could reach it.</summary>
    public string? Code { get; }
    public string? QrText { get; }

    /// <summary>Who asks to play now, or null.</summary>
    public LanVisitor? Visitor { get { lock (_gate) return _knock is { } knock ? new(knock.Name, knock.Returning) : null; } }

    /// <summary>Whether the guest of the last match dealt is still connected.</summary>
    public bool GuestHere { get { lock (_gate) return _game is { Guest.Ended.IsCompleted: false }; } }

    /// <summary>Whether someone new could ask to play now. After the first match only its guest can.</summary>
    private bool Free { get { lock (_gate) return !_closed && !_dealing && _knock == null && _guestKey == null; } }

    /// <summary><see cref="Visitor"/> or <see cref="GuestHere"/> changed. From any thread.</summary>
    public event Action? Changed;

    private async Task ListenAsync()
    {
        while (!_closing.IsCancellationRequested)
        {
            Stream connection;
            try { connection = await _listener.AcceptAsync(_closing.Token).ConfigureAwait(false); }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException error)
            {
                // Someone hung up before they were let in. The pause is for an error that stays.
                Trace.TraceWarning("A connection could not be taken: {0}", error.Message);
                try { await Task.Delay(100, _closing.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                continue;
            }
            if (Interlocked.Increment(ref _greetings) <= MostGreetings) _ = GreetAsync(connection);
            else { Interlocked.Decrement(ref _greetings); await connection.DisposeAsync().ConfigureAwait(false); }
        }
    }

    private async Task GreetAsync(Stream connection)
    {
        Knock? knock = null;
        try
        {
            using (var patience = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token))
            {
                patience.CancelAfter(GreetingTime);
                var problem = JoinProblem.Version;
                if (await Wire.ReceiveAsync(connection, Wire.GuestLimit, patience.Token).ConfigureAwait(false) is not { } message) return;
                if (Understand(message) is { } hello) (knock, problem) = Admit(hello, connection);
                await connection.WriteAsync(Wire.Write<HostMessage>(knock == null ? new Refused(problem) : new Asked(_name, knock.Key)), patience.Token).ConfigureAwait(false);
                if (knock == null) return;
            }
            var watching = knock.WatchAsync();
            knock.Told();
            Changed?.Invoke();
            if (await watching.ConfigureAwait(false)) await LeaveAsync(knock).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Trace.TraceWarning("A visitor could not be asked in: {0}", error.Message);
            knock?.Told();
            if (knock != null) await LeaveAsync(knock).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _greetings);
            if (knock == null) await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task LeaveAsync(Knock knock)
    {
        lock (_gate) { if (_knock != knock) return; _knock = null; }
        await knock.DisposeAsync().ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>What a visitor says, or null when it is not in this version's words.</summary>
    private static Hello? Understand(byte[] message)
    {
        try { return Wire.Read<Hello>(message) is { Protocol: Wire.Protocol, Content: not null, Deck: not null } hello ? hello : null; }
        catch (JsonException) { return null; }
    }

    private (Knock?, JoinProblem) Admit(Hello hello, Stream connection)
    {
        if (hello.Content.GetValueOrDefault(_rulesetId) != _catalog.ContentIdentities()[_rulesetId]) return (null, JoinProblem.Version);
        // Read and judged here: what the guest's device says about its own deck does not count.
        var deck = _catalog.ReadSavedDeck(GuestDeck, hello.Deck);
        if (!deck.Option.IsPlayableUnder(_rulesetId)) return (null, JoinProblem.Deck);
        string name = LanPlayer.CleanName(hello.Name);
        lock (_gate)
        {
            bool returning = _guestKey != null && hello.Key == _guestKey;
            if (_closed || _knock != null || _dealing || _game is { Match.IsOver: false } || _guestKey != null && !returning) return (null, JoinProblem.Busy);
            return (_knock = new(connection, name.Length == 0 ? "?" : name, returning ? _guestKey! : Guid.NewGuid().ToString("N"), returning, deck), default);
        }
    }
    private const string GuestDeck = "guest", HostDeck = "host";

    /// <summary>
    /// Lets the visitor in and deals. Returns the host player's seat, for their table; null when the visitor has just left. The guest's seat is played for from here on.
    /// Throws <see cref="ArgumentException"/>, and the visitor stays, when <paramref name="deck"/> cannot be played.
    /// </summary>
    /// <param name="deck">The host player's deck as its file's text.</param>
    public async Task<ISharedSeat?> AcceptAsync(string deck)
    {
        var own = _catalog.ReadSavedDeck(HostDeck, deck);
        if (!own.Option.IsPlayableUnder(_rulesetId)) throw new ArgumentException("The host's deck cannot be played under " + _rulesetId + ".", nameof(deck));
        Knock knock; Game? before;
        lock (_gate)
        {
            if (_closed || _dealing || _knock == null) return null;
            (knock, _knock, before, _dealing) = (_knock, null, _game, true);
        }
        SharedMatch? match = null;
        try
        {
            if (await knock.AnswerAsync().ConfigureAwait(false))
            {
                string guest = string.Equals(knock.Name, _name, StringComparison.OrdinalIgnoreCase) ? knock.Name + " (2)" : knock.Name;
                match = await _catalog.ShareAsync(HostDeck, GuestDeck, _rulesetId, saved: new Dictionary<string, SavedDeck> { [HostDeck] = own, [GuestDeck] = knock.Deck },
                    players: (_name, guest)).ConfigureAwait(false);
                Game game;
                lock (_gate)
                {
                    if (_closed) return null;
                    _game = game = new(match, SeatHost.Serve(match.Second, knock.Connection));
                    _guestKey = knock.Key;
                }
                _ = FollowAsync(game);
                if (before != null) await RetireAsync(before).ConfigureAwait(false);
                var seat = match.First;
                match = null;
                return seat;
            }
            return null;
        }
        finally
        {
            bool dealt = _game != before;
            lock (_gate) _dealing = false;
            if (match != null) await match.DisposeAsync().ConfigureAwait(false);
            if (!dealt) await knock.Connection.DisposeAsync().ConfigureAwait(false);
            Changed?.Invoke();
        }
    }

    /// <summary>The guest's connection ended: a match that was still going on cannot. Coming back to it is phase N4.</summary>
    private async Task FollowAsync(Game game)
    {
        await game.Guest.Ended.ConfigureAwait(false);
        await game.Match.StopAsync(LanConnection.Lost()).ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>Lets go of the guest's half. The host's seat belongs to their table.</summary>
    private static async Task RetireAsync(Game game)
    {
        await game.Guest.DisposeAsync().ConfigureAwait(false);
        await game.Match.Second.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Tells the guest of the last match whether the host's player waits for another one.</summary>
    public Task WishAsync(bool wanted)
    {
        Game? game;
        lock (_gate) game = _game;
        return game is { Match.IsOver: true } ? game.Guest.WishAsync(wanted) : Task.CompletedTask;
    }

    /// <summary>Tells the visitor no.</summary>
    public async Task DeclineAsync()
    {
        Knock? knock;
        lock (_gate) (knock, _knock) = (_knock, null);
        if (knock == null) return;
        try
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            if (await knock.AnswerAsync().ConfigureAwait(false)) await knock.Connection.WriteAsync(Wire.Write<HostMessage>(new Refused(JoinProblem.Declined)), patience.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException) { /* They are gone already. */ }
        await knock.DisposeAsync().ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>Stops listening and hangs up. A match that is going on stops for the guest; the host's seat stays with their table.</summary>
    public async ValueTask DisposeAsync()
    {
        Knock? knock; Game? game;
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            (knock, _knock, game) = (_knock, null, _game);
        }
        await _closing.CancelAsync().ConfigureAwait(false);
        _listener.Dispose();
        if (_answers != null) await _answers.DisposeAsync().ConfigureAwait(false);
        await _listening.ConfigureAwait(false);
        if (knock != null) await knock.DisposeAsync().ConfigureAwait(false);
        if (game != null) await RetireAsync(game).ConfigureAwait(false);
    }
}
