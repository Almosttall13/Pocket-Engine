using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;
using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>
/// A 64-bit fingerprint of a game's STATE - what the rules can still do from here - for recognising that two different routes arrived at the same position (a search's transposition table).
/// It is a hash of the state as the save format writes it, so a field added to the state is covered the moment it is saved, and a state difference the save would keep is one the fingerprint keeps.
/// What it ignores on purpose: the random stream (it says what WILL happen, not where we are), and the ORDER of the cards in the places where order carries no rule - the Bench (which slot each
/// Pokemon is in, unless a reaction is waiting on a Bench spot), the discard pile and the hand - so "play Pokemon A, then B" and "B, then A" arrive at the same position. (The deck's order does matter, and is kept.)
/// Two states with the same fingerprint are treated as one position: a collision would merge two that differ, which at 64 bits is a rounding error for a search of a few thousand states.
/// </summary>
internal static class StateFingerprint
{
    public static ulong Of(GameState state)
    {
        var canonical = state.WithCanonicalPileOrder(); // a shallow copy with the unordered piles sorted: the live game is never reordered, and a deep copy is not needed to read it
        return Hash(canonical);
    }

    /// <summary>The fingerprint of what one player knows: positions that differ only in the order of a deck or in which cards the other player holds are the same, as long as the hands and decks are as large.</summary>
    public static ulong Of(GameState state, string viewerId)
    {
        ulong hash = Hash(state.AsKnownTo(viewerId));
        foreach (string id in state.TurnOrder)
            if (state.Player(id) is var p) hash = (hash ^ (ulong)(p.Deck.Count * 1000 + p.Hand.Count)) * 0x9E3779B97F4A7C15UL;
        return hash;
    }

    private static ulong Hash(GameState canonical)
    {
        using var sink = new HashingWriter();
        using (var writer = new Utf8JsonWriter(sink)) JsonSerializer.Serialize(writer, canonical, SaveGameJson.Options);
        return sink.Result();
    }

    /// <summary>
    /// Takes the bytes the JSON writer produces and folds them into a 64-bit hash as they arrive, eight at a time, so nothing of the 20 KB document is kept: no byte array to grow and no byte-by-byte
    /// loop (the old FNV over a byte[] cost more than a third of the whole fingerprint). The hash depends only on the byte stream, never on how the writer happened to chunk it.
    /// </summary>
    private sealed class HashingWriter : IBufferWriter<byte>, IDisposable
    {
        private const ulong Prime = 0x9E3779B97F4A7C15UL;
        private byte[] _buffer = ArrayPool<byte>.Shared.Rent(8192);
        private int _filled;
        private ulong _hash = 14695981039346656037UL;
        private long _length;

        public void Advance(int count) { _filled += count; _length += count; }

        public Memory<byte> GetMemory(int sizeHint = 0) { Room(sizeHint); return _buffer.AsMemory(_filled); }

        public Span<byte> GetSpan(int sizeHint = 0) { Room(sizeHint); return _buffer.AsSpan(_filled); }

        private void Room(int sizeHint)
        {
            int need = Math.Max(sizeHint, 1);
            if (_buffer.Length - _filled >= need) return;
            Fold(final: false); // whole words go into the hash; the (fewer than eight) bytes left over move to the front
            if (_buffer.Length - _filled >= need) return;
            var bigger = ArrayPool<byte>.Shared.Rent(Math.Max(_buffer.Length * 2, _filled + need));
            Buffer.BlockCopy(_buffer, 0, bigger, 0, _filled);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = bigger;
        }

        private void Fold(bool final)
        {
            int words = _filled / 8;
            var span = _buffer.AsSpan(0, _filled);
            for (int i = 0; i < words; i++) Mix(MemoryMarshal.Read<ulong>(span.Slice(i * 8, 8)));
            int rest = _filled - words * 8;
            if (final && rest > 0)
            {
                ulong tail = 0;
                for (int i = 0; i < rest; i++) tail |= (ulong)_buffer[words * 8 + i] << (8 * i);
                Mix(tail);
                rest = 0;
            }
            else if (rest > 0) Buffer.BlockCopy(_buffer, words * 8, _buffer, 0, rest);
            _filled = rest;
        }

        private void Mix(ulong word)
        {
            _hash = (_hash ^ word) * Prime;
            _hash ^= _hash >> 32;
        }

        public ulong Result()
        {
            Fold(final: true);
            ulong h = _hash ^ (ulong)_length; // the length too, so a document and the same document padded with zero bytes differ
            h ^= h >> 33; h *= 0xFF51AFD7ED558CCDUL; h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53UL; h ^= h >> 33;
            return h;
        }

        public void Dispose() => ArrayPool<byte>.Shared.Return(_buffer);
    }
}
