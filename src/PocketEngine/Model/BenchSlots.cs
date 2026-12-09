using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketEngine.Model;

/// <summary>
/// A player's Bench: numbered slots, counted from 0, that keep their place. A Pokemon goes into the slot it was put in and stays there until it leaves; the slots
/// around it do not close up, so a Bench can have gaps (a Pokemon knocked out of slot 1 leaves slots 0 and 2 where they were). How many slots there are is the
/// ruleset's (<c>board.benchSize</c>); this collection only keeps which slot each Pokemon is in, and the rules decide which slots may be used.
/// <para>
/// Read as a list it is the Pokemon on the Bench in slot order, without the gaps, so <c>Count</c>, <c>foreach</c>, an index and LINQ mean what they meant when the
/// Bench was a plain list. <see cref="Add"/> puts a Pokemon in the first free slot (what every effect that "puts a Pokemon onto your Bench" does);
/// <see cref="Place"/> puts it in a named one (a player's own choice, and the slot a retreating Pokemon takes over); the indexer's setter swaps the Pokemon in a slot
/// for another without moving the slot.
/// </para>
/// In a save it is written as one array in slot order with <c>null</c> for each gap before the last Pokemon (<c>[a, null, b]</c>), so a Bench without gaps reads the
/// way the plain list did.
/// </summary>
[JsonConverter(typeof(BenchSlotsJsonConverter))]
public sealed class BenchSlots : IList<CardInstance>, IReadOnlyList<CardInstance>
{
    private readonly List<CardInstance> _cards = new();
    private readonly List<int> _slots = new(); // ascending, one per card in _cards

    public int Count => _cards.Count;
    bool ICollection<CardInstance>.IsReadOnly => false;

    /// <summary>The `index`-th Pokemon in slot order (not slot `index`: see <see cref="InSlot"/>). Setting it puts another Pokemon in the same slot.</summary>
    public CardInstance this[int index]
    {
        get => _cards[index];
        set => _cards[index] = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The slot of the `index`-th Pokemon in slot order.</summary>
    public int SlotAt(int index) => _slots[index];

    /// <summary>The slot this Pokemon is in, or -1 when it is not on this Bench.</summary>
    public int SlotOf(string instanceId)
    {
        int index = FindIndex(c => c.InstanceId == instanceId);
        return index < 0 ? -1 : _slots[index];
    }

    /// <summary>The Pokemon in `slot`, or null when the slot is empty.</summary>
    public CardInstance? InSlot(int slot)
    {
        int index = _slots.BinarySearch(slot);
        return index < 0 ? null : _cards[index];
    }

    public bool IsFree(int slot) => slot >= 0 && _slots.BinarySearch(slot) < 0;

    /// <summary>The lowest slot with nothing in it (which may be past the ruleset's last slot: the caller checks the Bench has room).</summary>
    public int FirstFreeSlot()
    {
        int slot = 0;
        foreach (int taken in _slots)
        {
            if (taken != slot) break;
            slot++;
        }
        return slot;
    }

    /// <summary>The empty slots among the first `size`, lowest first.</summary>
    public IEnumerable<int> FreeSlots(int size)
    {
        for (int slot = 0; slot < size; slot++)
            if (IsFree(slot)) yield return slot;
    }

    /// <summary>One past the highest slot in use: how wide the Bench would have to be to hold it as it is (0 when it is empty).</summary>
    public int Width => _slots.Count == 0 ? 0 : _slots[^1] + 1;

    /// <summary>Puts the Pokemon in the first free slot.</summary>
    public void Add(CardInstance item) => Place(item, FirstFreeSlot());

    public void AddRange(IEnumerable<CardInstance> items)
    {
        foreach (var item in items) Add(item);
    }

    /// <summary>Puts the Pokemon in `slot`, which must be empty.</summary>
    public void Place(CardInstance card, int slot)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (slot < 0) throw new ArgumentOutOfRangeException(nameof(slot), slot, "A Bench slot is counted from 0");
        int index = _slots.BinarySearch(slot);
        if (index >= 0) throw new InvalidOperationException($"Bench slot {slot} already holds {_cards[index].InstanceId}");
        index = ~index;
        _slots.Insert(index, slot);
        _cards.Insert(index, card);
    }

    /// <summary>Not supported: a Pokemon goes into a slot, not between two others (use <see cref="Place"/> or <see cref="Add"/>).</summary>
    void IList<CardInstance>.Insert(int index, CardInstance item) => throw new NotSupportedException("A Bench has slots: use Place or Add");

    public void RemoveAt(int index)
    {
        _cards.RemoveAt(index);
        _slots.RemoveAt(index);
    }

    public bool Remove(CardInstance item)
    {
        int index = IndexOf(item);
        if (index < 0) return false;
        RemoveAt(index);
        return true;
    }

    public int RemoveAll(Predicate<CardInstance> match)
    {
        int removed = 0;
        for (int i = _cards.Count - 1; i >= 0; i--)
            if (match(_cards[i])) { RemoveAt(i); removed++; }
        return removed;
    }

    public void Clear()
    {
        _cards.Clear();
        _slots.Clear();
    }

    public int FindIndex(Predicate<CardInstance> match) => _cards.FindIndex(match);
    public int IndexOf(CardInstance item) => _cards.IndexOf(item);
    public bool Contains(CardInstance item) => _cards.Contains(item);
    public void CopyTo(CardInstance[] array, int arrayIndex) => _cards.CopyTo(array, arrayIndex);

    /// <summary>The Pokemon in slot order (a struct enumerator: the Bench is walked on every rules check).</summary>
    public List<CardInstance>.Enumerator GetEnumerator() => _cards.GetEnumerator();
    IEnumerator<CardInstance> IEnumerable<CardInstance>.GetEnumerator() => _cards.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _cards.GetEnumerator();

    /// <summary>The Bench with each Pokemon in the slot it is in, `null` for each gap before the last one.</summary>
    public IReadOnlyList<CardInstance?> Positional()
    {
        var row = new CardInstance?[Width];
        for (int i = 0; i < _cards.Count; i++) row[_slots[i]] = _cards[i];
        return row;
    }

    /// <summary>A Bench with the same Pokemon in the same slots, each one made by `copy`.</summary>
    public BenchSlots CopyWith(Func<CardInstance, CardInstance> copy)
    {
        var bench = new BenchSlots();
        for (int i = 0; i < _cards.Count; i++) { bench._cards.Add(copy(_cards[i])); bench._slots.Add(_slots[i]); }
        return bench;
    }

    /// <summary>The Bench a list without gaps describes: its Pokemon in slots 0, 1, 2 ... in order.</summary>
    public static BenchSlots Of(IEnumerable<CardInstance> cards)
    {
        var bench = new BenchSlots();
        bench.AddRange(cards);
        return bench;
    }
}

/// <summary>Writes a <see cref="BenchSlots"/> as one array in slot order with null for each gap, and reads it back the same way.</summary>
internal sealed class BenchSlotsJsonConverter : JsonConverter<BenchSlots>
{
    public override BenchSlots Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("A Bench is an array of Pokemon (null for an empty slot)");
        var bench = new BenchSlots();
        int slot = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.Null)
                bench.Place(JsonSerializer.Deserialize<CardInstance>(ref reader, options) ?? throw new JsonException("A Bench slot holds a Pokemon or null"), slot);
            slot++;
        }
        return bench;
    }

    public override void Write(Utf8JsonWriter writer, BenchSlots value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var card in value.Positional())
        {
            if (card == null) writer.WriteNullValue();
            else JsonSerializer.Serialize(writer, card, options);
        }
        writer.WriteEndArray();
    }
}
