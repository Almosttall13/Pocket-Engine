using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace PocketEngine.Presentation;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(TextArgument), "text")]
[JsonDerivedType(typeof(NumberArgument), "number")]
[JsonDerivedType(typeof(EnergyArgument), "energy")]
[JsonDerivedType(typeof(StatusArgument), "status")]
[JsonDerivedType(typeof(NestedMessageArgument), "message")]
[JsonDerivedType(typeof(MessageListArgument), "list")]
[JsonDerivedType(typeof(StandingEffectArgument), "effect")]
[JsonDerivedType(typeof(ReasonArgument), "reason")]
public abstract record MessageArgument(string Name);
public sealed record TextArgument(string Name, string Value) : MessageArgument(Name);
public sealed record NumberArgument(string Name, long Value) : MessageArgument(Name);
public sealed record EnergyArgument(string Name, EnergyType? Value) : MessageArgument(Name);
public sealed record StatusArgument(string Name, StatusCondition? Value) : MessageArgument(Name);
public sealed record ReasonArgument(string Name, WinReason Value) : MessageArgument(Name);
public sealed record NestedMessageArgument(string Name, MessageRef Value) : MessageArgument(Name);
public enum MessageListStyle { Comma, Bullets, Paragraphs }
public sealed record MessageListArgument(string Name, ImmutableArray<MessageRef> Values, MessageListStyle Style) : MessageArgument(Name);
public sealed record StandingEffectArgument(string Name, string Label, int? Amount, string? Detail, int? Turn, bool Conditional) : MessageArgument(Name);
public sealed record MessageRef(string Key, ImmutableArray<MessageArgument> Arguments)
{
    public static MessageRef Empty { get; } = new("empty", []);
    public static MessageRef Create(string key, params MessageArgument[] arguments) => new(key, [.. arguments]);
}
public enum EventCategory { General, Turn, Played, Attack, Damage, Knockout, Energy, Status, Coin, Draw, Point, Choice }
public enum EventSeverity { Information, Important }
/// <summary>Identity is the engine event sequence within its owning match/session publication, never localized text.</summary>
public sealed record PresentedEvent(int EventSequence, MessageRef Message, EventCategory Category, EventSeverity Severity, long Revision);
