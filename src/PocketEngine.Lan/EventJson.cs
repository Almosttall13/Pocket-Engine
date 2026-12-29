using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Events;

namespace PocketEngine.Lan;

/// <summary>
/// A <see cref="GameEvent"/> as JSON, both ways: <c>{"seq","type","data"}</c>, or <c>{"seq","type","payload"}</c> for one that had hidden information removed and is
/// only its payload. It comes back as the same record with the same kinds of value in it, which the table's log and motion read by type.
/// </summary>
internal sealed class EventJson : JsonConverter<GameEvent>
{
    private sealed record Field(string Key, string Property, Type Type, bool Required);
    private sealed record Shape(ConstructorInfo Create, Field[] Fields, PropertyInfo[] Properties);

    private static readonly Dictionary<string, Type> Types = typeof(GameEventData).Assembly.GetTypes()
        .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(GameEventData))).ToDictionary(type => type.Name, StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Type, Shape> Shapes = new();

    /// <summary>What is in the event fields that are declared as just "object". A field missing here fails LanWireTests, and cannot be sent.</summary>
    internal static readonly IReadOnlyDictionary<(Type Event, string Property), Type> OpenFields = new Dictionary<(Type, string), Type>
    {
        [(typeof(SearchResolved), nameof(SearchResolved.Found))] = typeof(List<string>),
        [(typeof(HandRevealed), nameof(HandRevealed.Cards))] = typeof(List<Dictionary<string, string>>),
        [(typeof(CardsRevealed), nameof(CardsRevealed.Cards))] = typeof(List<Dictionary<string, string>>),
        [(typeof(DeckRevealed), nameof(DeckRevealed.Cards))] = typeof(List<Dictionary<string, string>>),
        [(typeof(DeckLooked), nameof(DeckLooked.Cards))] = typeof(List<Dictionary<string, string>>),
        [(typeof(CardsShuffledIntoDeck), nameof(CardsShuffledIntoDeck.Cards))] = typeof(List<Dictionary<string, string>>),
        [(typeof(AttackGateCheck), nameof(AttackGateCheck.Gate))] = typeof(string),
        [(typeof(CoinsFlipped), nameof(CoinsFlipped.Results))] = typeof(List<bool>),
        [(typeof(StatusRemoved), nameof(StatusRemoved.Status))] = typeof(List<string>),
        [(typeof(ChoicePending), nameof(ChoicePending.Options))] = typeof(List<string>),
        [(typeof(ChoicePending), nameof(ChoicePending.Candidates))] = typeof(List<Dictionary<string, object?>>),
        [(typeof(TargetsSelected), nameof(TargetsSelected.Selected))] = typeof(List<Dictionary<string, object?>>),
    };

    private static Shape ShapeOf(Type type) => Shapes.GetOrAdd(type, static type =>
    {
        var nullability = new NullabilityInfoContext();
        var create = type.GetConstructors().Single();
        var properties = create.GetParameters().Select(parameter => type.GetProperty(parameter.Name!)
            ?? throw new NotSupportedException(type.Name + "." + parameter.Name + " cannot be sent: it is not a property.")).ToArray();
        return new(create, [.. properties.Select(property => new Field(JsonNamingPolicy.CamelCase.ConvertName(property.Name), property.Name,
            property.PropertyType != typeof(object) ? property.PropertyType : OpenFields.GetValueOrDefault((type, property.Name))
                ?? throw new NotSupportedException(type.Name + "." + property.Name + " cannot be sent: say what is in it in " + nameof(EventJson) + "." + nameof(OpenFields) + "."),
            nullability.Create(property).ReadState == NullabilityState.NotNull))], properties);
    });

    public override void Write(Utf8JsonWriter writer, GameEvent value, JsonSerializerOptions options)
    {
        if (!Types.TryGetValue(value.Type, out var type)) throw new NotSupportedException("Unknown event " + value.Type + ".");
        var shape = ShapeOf(type);
        writer.WriteStartObject();
        writer.WriteNumber("seq", value.Seq);
        writer.WriteString("type", value.Type);
        writer.WriteStartObject(value.Data != null ? "data" : "payload");
        if (value.Data != null)
            for (int i = 0; i < shape.Fields.Length; i++) WriteField(shape.Fields[i], shape.Properties[i].GetValue(value.Data));
        else
            foreach (var (key, item) in value.Payload) WriteField(shape.Fields.FirstOrDefault(field => field.Key == key)
                ?? throw new NotSupportedException(value.Type + " has no field " + key + "."), item);
        writer.WriteEndObject();
        writer.WriteEndObject();

        void WriteField(Field field, object? item)
        {
            writer.WritePropertyName(field.Key);
            JsonSerializer.Serialize(writer, item, item?.GetType() ?? typeof(object), options);
        }
    }

    public override GameEvent Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("seq", out var seq) || seq.ValueKind != JsonValueKind.Number || !seq.TryGetInt32(out int number)
            || !root.TryGetProperty("type", out var name) || name.ValueKind != JsonValueKind.String || !Types.TryGetValue(name.GetString()!, out var type))
            throw new JsonException("Not a game event.");
        var shape = ShapeOf(type);
        if (root.TryGetProperty("payload", out var payload))
        {
            var left = new Dictionary<string, object?>();
            foreach (var (field, value) in Fields(payload))
                left[field.Key] = value.Deserialize((Nullable.GetUnderlyingType(field.Type) ?? field.Type).IsEnum ? typeof(string) : field.Type, options);
            return new() { Type = type.Name, Seq = number, Payload = left };
        }
        if (!root.TryGetProperty("data", out var data)) throw new JsonException("The event says nothing.");
        var arguments = new object?[shape.Fields.Length];
        foreach (var (field, value) in Fields(data)) arguments[Array.IndexOf(shape.Fields, field)] = value.Deserialize(field.Type, options);
        for (int i = 0; i < arguments.Length; i++)
            if (arguments[i] == null && shape.Fields[i].Required) throw new JsonException(type.Name + "." + shape.Fields[i].Property + " is required.");
        return new() { Type = type.Name, Seq = number, Data = (GameEventData)shape.Create.Invoke(arguments) };

        IEnumerable<(Field, JsonElement)> Fields(JsonElement from)
        {
            if (from.ValueKind != JsonValueKind.Object) throw new JsonException("The event's fields are missing.");
            foreach (var property in from.EnumerateObject())
                yield return (shape.Fields.FirstOrDefault(field => field.Key == property.Name) ?? throw new JsonException(type.Name + " has no field " + property.Name + "."), property.Value);
        }
    }

    /// <summary>The values in an event's lists of open records ({id, count}, a revealed board): words, numbers, yes or no, and lists of words.</summary>
    internal sealed class OpenValue : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => reader.GetInt32(),
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.StartArray => JsonSerializer.Deserialize<List<string>>(ref reader, options),
            _ => throw new JsonException("An event cannot hold this value."),
        };
        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value is not (string or int or bool or IEnumerable<string>)) throw new NotSupportedException("An event with a " + value.GetType().Name + " in it cannot be sent.");
            JsonSerializer.Serialize(writer, value, value.GetType(), options);
        }
    }
}
