using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace PocketEngine.Lan;

/// <summary>How a <see cref="LanLine"/> finds out that its connection is gone, and how it comes back.</summary>
/// <param name="Alive">Each end says this often that it is there.</param>
/// <param name="Silence">A connection on which nothing was heard for this long is gone: a network that is switched off says nothing.</param>
/// <param name="Retry">The guest's pause between two tries to come back.</param>
/// <param name="Patience">How long one try may take.</param>
/// <param name="Farewell">How long an end that leaves waits for its last words to arrive.</param>
public sealed record LanTiming(TimeSpan Alive, TimeSpan Silence, TimeSpan Retry, TimeSpan Patience, TimeSpan Farewell)
{
    public static LanTiming Default { get; } = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(1));
}

/// <summary>
/// One match's way between two devices, which outlives the connections under it. What one end writes the other end reads, all of it, once and in order, however often the
/// connection is lost meanwhile: each end keeps what the other has not confirmed, and says after a loss how far it had read. The seats at its ends
/// (<see cref="SeatHost"/>, <see cref="RemoteSeat"/>) use it like a connection and notice nothing but the wait.
/// <para>The guest's end comes back by itself, for as long as it is open; the host's end waits to be found again (<see cref="ReturnAsync"/>). It ends, and reading with it, when
/// either end leaves by disposing it. <see cref="Farewell"/> tells that from a line that was given up.</para>
/// <para>On a connection it sends frames: a letter, and then for data 'D' a 4-byte length and the bytes, for a sign of life 'A' the 8-byte count of what was read so far.
/// The farewell 'B' has nothing after it.</para>
/// </summary>
public sealed class LanLine : Stream
{
    private const int LargestFrame = 16 * 1024;
    /// <summary>More than this unread, and the connection is not read further; more than this unconfirmed, and the other end is not playing.</summary>
    private const int MostUnread = 1024 * 1024, MostKept = 16 * 1024 * 1024;

    /// <summary>One connection under the line.</summary>
    private sealed class Link(Stream connection, long from)
    {
        public Stream Connection => connection;
        /// <summary>The next byte to send, counted from the line's start.</summary>
        public long Next = from;
        public readonly CancellationTokenSource Cut = new();
        public readonly SemaphoreSlim Wake = new(0);
        public long Heard = Environment.TickCount64;
        /// <summary>The line's own reader is behind, so that nothing is taken from the connection.</summary>
        public volatile bool Holding;
        /// <summary>Completes once nothing reads or writes the connection any more.</summary>
        public Task Over = Task.CompletedTask;
    }

    private readonly LanTiming _timing;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _returning = new(1), _arrived = new(0), _room = new(0), _nudge = new(0);
    private readonly CancellationTokenSource _ended = new();
    private readonly Queue<byte[]> _unread = new();
    /// <summary>How much of the first unread piece has been read.</summary>
    private int _begun;
    private readonly Queue<byte[]> _kept = new();
    /// <summary>Counted in bytes from the line's start: what was written, up to where the other end has confirmed it, and what was read from the other end.</summary>
    private long _written, _confirmed, _received;
    private int _unreadBytes;
    /// <summary>What <see cref="Arrivals"/> waits for: where a message ends, and when it began.</summary>
    private readonly Queue<(long End, long Since)> _timed = new();
    private Link? _link;
    private bool _leaving, _over;
    private long _awaySince;

    private LanLine(string id, LanTiming timing) { Id = id; _timing = timing; }

    /// <summary>The host's end, over the connection the guest came on.</summary>
    internal static LanLine ForHost(string id, Stream connection, LanTiming timing)
    {
        var line = new LanLine(id, timing);
        line.Start(connection, 0);
        return line;
    }

    /// <summary>The guest's end. Without a connection it starts by coming back to the host.</summary>
    internal static LanLine ForGuest(string id, Stream? connection, IReadOnlyList<IPEndPoint> hosts, LanTiming timing)
    {
        var line = new LanLine(id, timing);
        if (connection != null) line.Start(connection, 0); else line._awaySince = Environment.TickCount64;
        _ = Task.Run(() => line.ComeBackAsync(hosts));
        return line;
    }

    /// <summary>What the guest says to come back to this line. Only the two ends know it.</summary>
    internal string Id { get; }

    /// <summary>How long there has been no connection; null while there is one, and once the line has ended.</summary>
    public TimeSpan? Away { get { lock (_gate) return _over || _link != null ? null : TimeSpan.FromMilliseconds(Environment.TickCount64 - _awaySince); } }
    /// <summary>How often the connection was lost.</summary>
    public int Losses { get { lock (_gate) return _losses; } }
    private int _losses;
    /// <summary>How long it took until the other end had confirmed each timed message, so a little longer than until it had it. One during which the connection was lost does not count.</summary>
    public LanTimes Arrivals { get; } = new();
    /// <summary>The other end has left on purpose.</summary>
    public bool Farewell { get; private set; }
    /// <summary>The line has ended for good.</summary>
    public bool Over { get { lock (_gate) return _over; } }
    /// <summary><see cref="Away"/> or <see cref="Over"/> changed. From any thread.</summary>
    public event Action? Changed;

    /// <summary>The device was asleep, or its network is back: finds out sooner whether the connection still is there, and does not wait for the next try to come back.</summary>
    public void Nudge()
    {
        lock (_gate)
        {
            if (_over) return;
            if (_link is { } link)
            {
                // Heard long ago as far as the watch is concerned: the other end has two signs of life left to be heard.
                link.Heard = Math.Min(link.Heard, Environment.TickCount64 - (long)(_timing.Silence - 2 * _timing.Alive).TotalMilliseconds);
                Signal(link.Wake);
            }
            else Signal(_nudge);
        }
    }

    // ---- The connections ----

    private bool Start(Stream connection, long read)
    {
        Link link;
        lock (_gate)
        {
            if (_over || _leaving || read < _confirmed || read > _written) return false;
            Confirm(read);
            _link = link = new(connection, read);
            link.Over = Task.Run(() => RunAsync(link));
        }
        return true;
    }

    private async Task RunAsync(Link link)
    {
        var parts = new[] { SendAsync(link), ReceiveAsync(link), WatchAsync(link) };
        await Task.WhenAny(parts).ConfigureAwait(false);
        await link.Cut.CancelAsync().ConfigureAwait(false);
        await link.Connection.DisposeAsync().ConfigureAwait(false);
        try { await Task.WhenAll(parts).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* Cut by one of the others. */ }
        catch (Exception error) { Trace.TraceWarning("A connection to the other player ended: {0}", error.Message); }
        bool lost;
        lock (_gate)
        {
            if (lost = _link == link) { _link = null; _awaySince = Environment.TickCount64; _losses++; _timed.Clear(); }
            if (Farewell || _leaving) { End(); lost = true; }
        }
        if (lost) Changed?.Invoke();
    }

    /// <summary>Sends what is written, a sign of life now and then and whenever something was read, and the farewell after the last of it.</summary>
    private async Task SendAsync(Link link)
    {
        var cut = link.Cut.Token;
        long signed = 0, told = 0;
        while (true)
        {
            ReadOnlyMemory<byte> next; bool leaving; long received;
            lock (_gate) { next = From(link.Next); leaving = _leaving; received = _received; }
            if (signed == 0 || received > told || Environment.TickCount64 - signed >= _timing.Alive.TotalMilliseconds)
            {
                var alive = new byte[9]; alive[0] = (byte)'A';
                BinaryPrimitives.WriteInt64BigEndian(alive.AsSpan(1), received);
                await link.Connection.WriteAsync(alive, cut).ConfigureAwait(false);
                signed = Environment.TickCount64; told = received;
            }
            if (next.Length > 0)
            {
                var frame = new byte[5 + next.Length]; frame[0] = (byte)'D';
                BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1), next.Length);
                next.CopyTo(frame.AsMemory(5));
                await link.Connection.WriteAsync(frame, cut).ConfigureAwait(false);
                link.Next += next.Length;
            }
            else if (leaving)
            {
                await link.Connection.WriteAsync(new[] { (byte)'B' }, cut).ConfigureAwait(false);
                // The other end hangs up when it has read this. Hanging up first could take the last words with it.
                await Task.Delay(_timing.Farewell, cut).ConfigureAwait(false);
                return;
            }
            else await link.Wake.WaitAsync(_timing.Alive, cut).ConfigureAwait(false);
        }
    }

    private async Task ReceiveAsync(Link link)
    {
        var cut = link.Cut.Token;
        var head = new byte[8];
        while (true)
        {
            await link.Connection.ReadExactlyAsync(head.AsMemory(0, 1), cut).ConfigureAwait(false);
            switch ((char)head[0])
            {
                case 'D':
                    await link.Connection.ReadExactlyAsync(head.AsMemory(0, 4), cut).ConfigureAwait(false);
                    int length = BinaryPrimitives.ReadInt32BigEndian(head);
                    if (length is <= 0 or > LargestFrame) throw new InvalidDataException("The connection does not carry a match.");
                    var data = new byte[length];
                    await link.Connection.ReadExactlyAsync(data, cut).ConfigureAwait(false);
                    // Counted only once all of it is here: what was cut off comes again.
                    lock (_gate) { _received += length; _unread.Enqueue(data); _unreadBytes += length; Signal(_arrived); Signal(link.Wake); }
                    while (true)
                    {
                        lock (_gate) link.Holding = _unreadBytes > MostUnread;
                        if (!link.Holding) break;
                        await _room.WaitAsync(cut).ConfigureAwait(false);
                    }
                    break;
                case 'A':
                    await link.Connection.ReadExactlyAsync(head, cut).ConfigureAwait(false);
                    long read = BinaryPrimitives.ReadInt64BigEndian(head);
                    lock (_gate)
                    {
                        if (read < _confirmed || read > _written) throw new InvalidDataException("The other end has read what was never sent.");
                        Confirm(read);
                    }
                    break;
                case 'B':
                    lock (_gate) Farewell = true;
                    return;
                default: throw new InvalidDataException("The connection does not carry a match.");
            }
            Volatile.Write(ref link.Heard, Environment.TickCount64);
        }
    }

    private async Task WatchAsync(Link link)
    {
        while (true)
        {
            await Task.Delay(_timing.Alive / 2, link.Cut.Token).ConfigureAwait(false);
            if (link.Holding) Volatile.Write(ref link.Heard, Environment.TickCount64);
            else if (Environment.TickCount64 - Volatile.Read(ref link.Heard) > _timing.Silence.TotalMilliseconds) throw new TimeoutException("Nothing was heard any more.");
        }
    }

    /// <summary>Up to one frame of what is written, from a byte on. <see cref="_gate"/> is held.</summary>
    private ReadOnlyMemory<byte> From(long next)
    {
        long start = _written - _kept.Sum(piece => (long)piece.Length);
        foreach (var piece in _kept)
        {
            if (next < start + piece.Length) return piece.AsMemory((int)(next - start), (int)Math.Min(LargestFrame, start + piece.Length - next));
            start += piece.Length;
        }
        return default;
    }
    /// <summary>The other end has read this far, so that much is never sent again. <see cref="_gate"/> is held.</summary>
    private void Confirm(long read)
    {
        _confirmed = read;
        long start = _written - _kept.Sum(piece => (long)piece.Length);
        while (_kept.TryPeek(out var piece) && start + piece.Length <= read) { start += piece.Length; _kept.Dequeue(); }
        while (_timed.TryPeek(out var timed) && timed.End <= read) { _timed.Dequeue(); Arrivals.Add(timed.Since); }
    }

    /// <summary>
    /// The guest is back, on this connection, and has read this far: the host's end goes on with it, whatever became of the one before. False when it cannot; the connection is
    /// then still the caller's.
    /// </summary>
    internal async Task<bool> ReturnAsync(Stream connection, long read, CancellationToken cancellation)
    {
        await _returning.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            Link? before; long received;
            lock (_gate) before = _link;
            if (before != null) { await before.Cut.CancelAsync().ConfigureAwait(false); await before.Over.WaitAsync(cancellation).ConfigureAwait(false); }
            lock (_gate)
            {
                if (_over || _leaving || read < _confirmed || read > _written) return false;
                received = _received;
            }
            await connection.WriteAsync(Wire.Write<HostMessage>(new Resumed(received)), cancellation).ConfigureAwait(false);
            if (!Start(connection, read)) return false;
        }
        finally { _returning.Release(); }
        Changed?.Invoke();
        return true;
    }

    /// <summary>The guest's end: whenever there is no connection, asks the host for its line again.</summary>
    /// <param name="hosts">Every address the host may have, the one it answered at first.</param>
    private async Task ComeBackAsync(IReadOnlyList<IPEndPoint> hosts)
    {
        for (int tries = 0; ; tries++)
        {
            if (_ended.IsCancellationRequested) return;
            // The address that worked, and now and then all of them: the host may be reached another way since.
            var ask = tries % 2 == 0 ? [hosts[0]] : hosts;
            Link? link; long received;
            lock (_gate) { link = _link; received = _received; }
            try
            {
                if (link != null) { await link.Over.WaitAsync(_ended.Token).ConfigureAwait(false); continue; }
                if (await AskAsync(ask, received).ConfigureAwait(false)) continue;
                await _nudge.WaitAsync(_timing.Retry, _ended.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_ended.IsCancellationRequested) { return; }
        }
    }

    private async Task<bool> AskAsync(IReadOnlyList<IPEndPoint> hosts, long received)
    {
        Stream? connection = null;
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(_ended.Token);
        patience.CancelAfter(_timing.Patience);
        try
        {
            (connection, _) = await LanConnection.ConnectAsync(hosts, patience.Token).ConfigureAwait(false);
            await connection.WriteAsync(Wire.Write<VisitorMessage>(new Back(Wire.Protocol, Id, received)), patience.Token).ConfigureAwait(false);
            if (await Wire.ReceiveAsync(connection, Wire.GuestLimit, patience.Token).ConfigureAwait(false) is { } answer)
                switch (Wire.Read<HostMessage>(answer))
                {
                    case Resumed resumed when Start(connection, resumed.Received): connection = null; Changed?.Invoke(); return true;
                    // The host is there and has no such line any more, or the two ends do not fit.
                    case Resumed or Refused: lock (_gate) End(); Changed?.Invoke(); return true;
                }
        }
        catch (OperationCanceledException) when (!_ended.IsCancellationRequested) { /* Nobody answered in time. */ }
        // Not back yet, or another device has the address meanwhile.
        catch (Exception error) when (error is SocketException or IOException or ObjectDisposedException or JsonException or InvalidDataException) { }
        finally { if (connection != null) await connection.DisposeAsync().ConfigureAwait(false); }
        return false;
    }

    /// <summary>Nothing more comes or goes. <see cref="_gate"/> is held.</summary>
    private void End()
    {
        if (_over) return;
        _over = true;
        _ = _ended.CancelAsync(); // whoever waits for it goes on elsewhere, not under the lock
        Signal(_arrived);
    }

    // ---- The stream the seats use ----

    /// <summary>What the other end wrote next. 0 once the line has ended and everything that arrived is read. One reader at a time.</summary>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            lock (_gate)
            {
                if (_unread.TryPeek(out var piece))
                {
                    int count = Math.Min(piece.Length - _begun, buffer.Length);
                    piece.AsMemory(_begun, count).CopyTo(buffer);
                    _begun += count; _unreadBytes -= count;
                    if (_begun == piece.Length) { _unread.Dequeue(); _begun = 0; }
                    if (_unreadBytes <= MostUnread) Signal(_room);
                    return count;
                }
                if (_over) return 0;
            }
            await _arrived.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
    /// <summary>Wakes the one who waits, now or when they come to wait. <see cref="_gate"/> is held.</summary>
    private static void Signal(SemaphoreSlim waiting) { if (waiting.CurrentCount == 0) waiting.Release(); }

    /// <summary>Takes a message to send, and does not wait for it to be sent: without a connection that is later. Throws <see cref="IOException"/> once the line has ended.</summary>
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => Write(buffer, null);

    /// <summary>The same, and its way is timed (<see cref="Arrivals"/>) from <paramref name="since"/>, a <see cref="Stopwatch"/> timestamp.</summary>
    internal ValueTask Write(ReadOnlyMemory<byte> buffer, long? since)
    {
        lock (_gate)
        {
            if (_over || _leaving) throw new IOException("The other player is gone.");
            if (_written - _confirmed > MostKept) { End(); throw new IOException("The other end does not read."); }
            if (buffer.Length == 0) return ValueTask.CompletedTask;
            _kept.Enqueue(buffer.ToArray());
            _written += buffer.Length;
            if (_link is { } link) { if (since is { } began) _timed.Enqueue((_written, began)); Signal(link.Wake); }
        }
        return ValueTask.CompletedTask;
    }

    /// <summary>Leaves: what was written is still sent, with a farewell, if there is a connection to send it on.</summary>
    public override async ValueTask DisposeAsync()
    {
        Link? link;
        lock (_gate)
        {
            _leaving = true;
            link = _link;
            if (link == null) End(); else Signal(link.Wake);
        }
        if (link != null)
        {
            try { await link.Over.WaitAsync(_timing.Farewell).ConfigureAwait(false); }
            catch (TimeoutException) { await link.Cut.CancelAsync().ConfigureAwait(false); await link.Over.ConfigureAwait(false); }
            lock (_gate) End();
        }
        await base.DisposeAsync().ConfigureAwait(false);
    }

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
