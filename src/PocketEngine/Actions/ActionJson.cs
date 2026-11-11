using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketEngine.Actions;

/// <summary>
/// The wire format of a <see cref="PlayerAction"/>: one JSON object with a "type" and camelCase fields, e.g.
/// <c>{"type":"attack","playerId":"A","attackId":"a1-001-1"}</c>. It is what a network client sends, what a replay file holds and what a bug report can attach.
/// Reading is strict because the text may come from anywhere: an unknown "type", an unknown field, a missing required field or a wrong kind of value is a
/// <see cref="JsonException"/> (see <see cref="TryDeserialize"/>), never a half-read action. Reading says nothing about legality: whatever it returns still goes through admission.
/// </summary>
public static class ActionJson
{
    /// <summary>The options every engine file format shares (actions, recordings): camelCase, no nulls written, strict on read, enums by name.</summary>
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    public static string Serialize(PlayerAction action) => JsonSerializer.Serialize(action, Options);

    /// <summary>The action the text describes. Throws <see cref="JsonException"/> for text that is not a well-formed action.</summary>
    public static PlayerAction Deserialize(string json)
    {
        try
        {
            var action = JsonSerializer.Deserialize<PlayerAction>(json, Options) ?? throw new JsonException("The text is JSON null, not an action");
            RequireNonNull(action, action.GetType().Name);
            return action;
        }
        // No "type" at all: the serializer cannot pick an action class and says so with a NotSupportedException, which is still just bad input.
        catch (NotSupportedException ex) { throw new JsonException("The text names no action type (it has no \"type\"): " + ex.Message, ex); }
    }

    /// <summary>Like <see cref="Deserialize"/>, but a malformed action is `false` and the reason, not an exception: a server answering a bad message.</summary>
    public static bool TryDeserialize(string json, out PlayerAction? action, out string? error)
    {
        try { action = Deserialize(json); error = null; return true; }
        catch (JsonException ex) { action = null; error = ex.Message; return false; }
    }

    /// <summary>
    /// System.Text.Json (.NET 8) fills a constructor parameter the text left out with null, even for a non-nullable one, so a missing "attackId" would arrive as an action
    /// with a null id and fail somewhere inside the engine. Here every member the code declares non-nullable must have a value: the action, its choice data and their lists.
    /// </summary>
    internal static void RequireNonNull(object? value, string path)
    {
        if (value == null) return;
        var type = value.GetType();
        if (type.Assembly != typeof(PlayerAction).Assembly) return;
        var context = new System.Reflection.NullabilityInfoContext();
        foreach (var property in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead) continue;
            var member = property.GetValue(value);
            var info = context.Create(property);
            if (member == null)
            {
                if (!property.PropertyType.IsValueType && info.ReadState == System.Reflection.NullabilityState.NotNull)
                    throw new JsonException($"{path}.{property.Name} is required");
                continue;
            }
            if (member is string) continue;
            if (member is System.Collections.IEnumerable items)
            {
                int i = 0;
                foreach (var item in items) { if (item == null) throw new JsonException($"{path}.{property.Name}[{i}] must not be null"); RequireNonNull(item, $"{path}.{property.Name}[{i}]"); i++; }
            }
            else RequireNonNull(member, $"{path}.{property.Name}");
        }
    }
}
