using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PocketEngine.Events;
using PocketEngine.Lan;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>What goes over a LAN connection comes back as it was (Milestone 11, phase N2).</summary>
public static class LanWireTests
{
    private static readonly Type[] EventTypes = [.. typeof(GameEventData).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(GameEventData)))];
    private static readonly JsonSerializerOptions Options = new(PocketEngine.Actions.ActionJson.Options) { Converters = { new Lan.EventJson(), new Lan.EventJson.OpenValue() } };

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("LAN wire: every event type comes back the same record with the same kinds of value, with every field filled and with only the required ones", () =>
        {
            Check.True(EventTypes.Length > 60, "found the event types");
            foreach (var type in EventTypes)
                foreach (bool full in new[] { true, false })
                {
                    var sent = new GameEvent { Type = type.Name, Seq = 7, Data = Sample(type, full) };
                    var got = There(sent);
                    Check.Eq(7, got.Seq); Check.Eq(type, got.Data!.GetType());
                    foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)) Same(property.GetValue(sent.Data), property.GetValue(got.Data), type.Name + "." + property.Name);
                    SamePayload(sent, got);
                }
        });
        yield return ("LAN wire: an event with something hidden comes back without its data and with the same payload, and what was hidden is not sent", () =>
        {
            int hiding = 0;
            foreach (var type in EventTypes.Where(t => t.GetProperty("Redact") != null))
            {
                hiding++;
                var full = Sample(type, full: true);
                var hidden = type.GetProperties().Where(p => p.Name is not ("Audience" or "Redact" or "PlayerId")).Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).ToArray();
                foreach (var keys in hidden.Select(key => new List<string> { key }).Append([]))
                {
                    var shape = type.GetProperty("Redact")!;
                    var data = With(full, shape, keys);
                    var sent = new GameEvent { Type = type.Name, Seq = 3, Data = data }.ProjectFor("somebody else");
                    Check.True(sent.Data == null);
                    var got = There(sent);
                    Check.True(got.Data == null, "still only a payload");
                    SamePayload(sent, got);
                    Check.False(keys.Any(got.Payload.ContainsKey), type.Name);
                }
            }
            Check.True(hiding >= 8, "found the events that hide something");
        });
        yield return ("LAN wire: an event that is not one is refused", () =>
        {
            foreach (string bad in new[] { "1", "{}", "{\"seq\":1,\"type\":\"Nothing\",\"data\":{}}", "{\"seq\":1,\"type\":\"TurnEnded\"}", "{\"seq\":1,\"type\":\"TurnEnded\",\"data\":{}}",
                "{\"seq\":1,\"type\":\"TurnEnded\",\"data\":{\"playerId\":null}}", "{\"seq\":1,\"type\":\"TurnEnded\",\"data\":{\"playerId\":\"A\",\"more\":1}}", "{\"seq\":\"1\",\"type\":\"TurnEnded\",\"data\":{\"playerId\":\"A\"}}" })
                Check.Throws<JsonException>(() => JsonSerializer.Deserialize<GameEvent>(bad, Options));
        });
        yield return ("LAN wire: a message is read whole however it arrives, one over the limit is read past, and a length that is none ends it", () =>
        {
            var first = Wire.Write<GuestMessage>(new Concede(1)); var last = Wire.Write<GuestMessage>(new Concede(2));
            var large = new byte[4 + 100_000]; System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(large, 100_000);
            var stream = new Crumbs([.. first, .. large, .. last]);
            Check.Eq(1L, Wire.Read<GuestMessage>(Next(stream)!).Id);
            Check.Eq(0, Next(stream)!.Length, "too long");
            Check.Eq(2L, Wire.Read<GuestMessage>(Next(stream)!).Id);
            Check.True(Next(stream) == null, "the end");
            Check.Throws<InvalidDataException>(() => Next(new MemoryStream(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n"))));
            Check.Throws<EndOfStreamException>(() => Next(new MemoryStream(first[..^1])));
            Check.Throws<EndOfStreamException>(() => Next(new MemoryStream(first[..2])));
        });
    }

    private static byte[]? Next(Stream stream) => Wire.ReceiveAsync(stream, Wire.GuestLimit).GetAwaiter().GetResult();
    private static GameEvent There(GameEvent evt) => JsonSerializer.Deserialize<GameEvent>(JsonSerializer.Serialize(evt, Options), Options)!;

    /// <summary>Gives a few bytes at a time, as a network may.</summary>
    private sealed class Crumbs(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => base.ReadAsync(buffer[..Math.Min(buffer.Length, 3)], cancellationToken);
    }

    private static GameEventData With(GameEventData data, PropertyInfo property, object value)
    {
        var create = data.GetType().GetConstructors().Single();
        return (GameEventData)create.Invoke([.. create.GetParameters().Select(p => p.Name == property.Name ? value : data.GetType().GetProperty(p.Name!)!.GetValue(data))]);
    }

    private static GameEventData Sample(Type type, bool full)
    {
        var create = type.GetConstructors().Single(); var nullability = new NullabilityInfoContext(); int number = 1;
        Check.Seq(create.GetParameters().Select(p => p.Name), type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name), type.Name + ": a property outside the constructor would not be sent");
        return (GameEventData)create.Invoke([.. create.GetParameters().Select(p =>
        {
            var property = type.GetProperty(p.Name!)!;
            if (!full && nullability.Create(property).ReadState == NullabilityState.Nullable) return null;
            var declared = property.PropertyType != typeof(object) ? property.PropertyType
                : Lan.EventJson.OpenFields.TryGetValue((type, p.Name!), out var open) ? open : throw new Exception(type.Name + "." + p.Name + " is an object: say what is in it in the LAN project's EventJson.OpenFields");
            return Value(Nullable.GetUnderlyingType(declared) ?? declared, type.Name + "." + p.Name);
        })]);
        object Value(Type of, string where) =>
            of == typeof(string) ? "word " + number++ : of == typeof(int) ? number++ : of == typeof(bool) ? number++ % 2 == 0 : of.IsEnum ? Enum.GetValues(of).GetValue(number++ % Enum.GetValues(of).Length)!
            : of == typeof(List<string>) || of == typeof(IReadOnlyList<string>) ? new List<string> { "a" + number++, "b" }
            : of == typeof(List<bool>) || of == typeof(IReadOnlyList<bool>) ? new List<bool> { true, false }
            : of == typeof(List<Dictionary<string, string>>) ? new List<Dictionary<string, string>> { new() { ["instanceId"] = "ci-" + number++, ["definitionKey"] = "k" }, new() }
            : of == typeof(List<Dictionary<string, object?>>) ? new List<Dictionary<string, object?>> { new() { ["id"] = "x", ["count"] = number++, ["yes"] = true, ["none"] = null, ["list"] = new List<string> { "l" } } }
            : throw new Exception(where + " has a type this test has no sample of: " + of);
    }

    private static void SamePayload(GameEvent sent, GameEvent got)
    {
        Check.Seq(sent.Payload.Keys, got.Payload.Keys, sent.Type);
        foreach (var (key, value) in sent.Payload) Same(value, got.Payload[key], sent.Type + " payload " + key);
    }

    /// <summary>Equal, and the same kind of value to the code that reads it: a number is no string and a list of words is a list of words.</summary>
    private static void Same(object? sent, object? got, string where)
    {
        Check.Eq(JsonSerializer.Serialize(sent), JsonSerializer.Serialize(got), where);
        Check.Eq(Kind(sent), Kind(got), where);
        if (sent is IEnumerable and not string)
            foreach (var (a, b) in ((IEnumerable)sent).Cast<object?>().Zip(((IEnumerable)got!).Cast<object?>()))
                if (a is KeyValuePair<string, object?> x && b is KeyValuePair<string, object?> y) Same(x.Value, y.Value, where + "." + x.Key);
                else if (a is KeyValuePair<string, string> k && b is KeyValuePair<string, string> l) { Check.Eq(k.Key, l.Key, where); Same(k.Value, l.Value, where + "." + k.Key); }
                else Same(a, b, where);
        static string Kind(object? value) => value switch
        {
            null => "null", string => "word", IEnumerable<string> => "words", IEnumerable<bool> => "flips",
            IEnumerable<IReadOnlyDictionary<string, string>> => "cards", IEnumerable<IReadOnlyDictionary<string, object?>> => "records", _ => value.GetType().Name,
        };
    }
}
