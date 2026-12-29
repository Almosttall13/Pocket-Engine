using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;

namespace PocketEngine.Lan;

/// <summary>What the host sends. No message names a player to act for: a connection speaks for the one player it was opened for.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Welcome), "welcome")]
[JsonDerivedType(typeof(Moved), "moved")]
[JsonDerivedType(typeof(Stopped), "stopped")]
[JsonDerivedType(typeof(Reply), "reply")]
[JsonDerivedType(typeof(Asked), "asked")]
[JsonDerivedType(typeof(Refused), "refused")]
[JsonDerivedType(typeof(Again), "again")]
[JsonDerivedType(typeof(LetIn), "letIn")]
[JsonDerivedType(typeof(Resumed), "resumed")]
internal abstract record HostMessage;
/// <summary>The first message: whose seat this is, and the board as it stands.</summary>
internal sealed record Welcome(int Protocol, string PlayerId, string RulesetId, WireUpdate Update) : HostMessage;
internal sealed record Moved(WireUpdate Update) : HostMessage;
/// <summary>The match cannot go on.</summary>
internal sealed record Stopped(OperationOutcome Outcome) : HostMessage;
/// <summary>
/// The answer to the request with this id; 0 for a message that could not be read. An accepted move brings the updates it led to in the same message, so the guest's
/// table never sees its answer accepted and the board still without it.
/// </summary>
internal sealed record Reply(long Id, OperationOutcome Outcome, DecisionRefusal? Refusal = null, ResponseValidation? Validation = null,
    IReadOnlyList<WireUpdate>? Updates = null, OperationOutcome? Stopped = null) : HostMessage;

/// <summary>The first answer to a <see cref="Hello"/>: the host's player is being asked. A <see cref="LetIn"/> or <see cref="Refused"/> follows.</summary>
/// <param name="Key">What the guest says to be known again when they come back for another match.</param>
/// <param name="Line">What the guest says to come back to the match this may become (<see cref="Back"/>).</param>
internal sealed record Asked(string HostName, string Key, string Line) : HostMessage;
/// <summary>The host's player said yes. From here on the connection carries the frames of a <see cref="LanLine"/>, and the match's messages are in those.</summary>
internal sealed record LetIn : HostMessage;
/// <summary>The answer to <see cref="Back"/>, after which the connection carries the line's frames again.</summary>
/// <param name="Received">How many bytes the host has read of what the guest wrote on the line.</param>
internal sealed record Resumed([property: JsonRequired] long Received) : HostMessage;
/// <summary>The visitor cannot play, and the connection ends.</summary>
internal sealed record Refused([property: JsonRequired] JoinProblem Problem) : HostMessage;

/// <summary>After the result: whether the host's player waits for another match. The guest asks for it as for the first one, with <see cref="Asked.Key"/>.</summary>
internal sealed record Again([property: JsonRequired] bool Wanted) : HostMessage;

/// <summary>What a visitor says first (<see cref="LanHost"/>), before there is a seat to speak for.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Back), "back")]
internal abstract record VisitorMessage([property: JsonRequired] int Protocol);
/// <summary>Asks to play.</summary>
/// <param name="Content">The cards and rules on the guest's device, by ruleset (<see cref="PreparedMatchCatalog.ContentIdentities"/>).</param>
/// <param name="Deck">The deck as its file's text.</param>
internal sealed record Hello(int Protocol, string Name, IReadOnlyDictionary<string, string> Content, string Deck, string? Key = null) : VisitorMessage(Protocol);
/// <summary>The guest of a match that is going on has lost the connection and is back. A <see cref="Resumed"/> or <see cref="Refused"/> follows.</summary>
/// <param name="Received">How many bytes the guest has read of what the host wrote on the line.</param>
internal sealed record Back(int Protocol, string Line, [property: JsonRequired] long Received) : VisitorMessage(Protocol);

/// <summary>What the guest asks. Each request gets one <see cref="Reply"/>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Submit), "submit")]
[JsonDerivedType(typeof(Validate), "validate")]
[JsonDerivedType(typeof(Concede), "concede")]
internal abstract record GuestMessage([property: JsonRequired] long Id);
internal sealed record Submit(long Id, [property: JsonRequired] long Decision, Answer? Answer) : GuestMessage(Id);
internal sealed record Validate(long Id, [property: JsonRequired] long Decision, Answer? Answer) : GuestMessage(Id);
internal sealed record Concede(long Id) : GuestMessage(Id);

internal enum AnswerKind { Action, Opening, Choice }

/// <summary>A <see cref="MatchIntent"/>. An unfinished draft is one too, so only what no table could send is turned away here; the host's session judges the rest.</summary>
internal sealed record Answer([property: JsonRequired] AnswerKind Kind, string? Action = null, string? Active = null, IReadOnlyList<string>? Bench = null, ChoiceAnswer? Choice = null)
{
    public static Answer? Of(MatchIntent? intent) => intent switch
    {
        null => null,
        SelectActionIntent action => new(AnswerKind.Action, Action: action.Id.Value),
        PlaceOpeningIntent opening => new(AnswerKind.Opening, Active: opening.ActiveId, Bench: opening.BenchIds.IsDefault ? null : opening.BenchIds),
        AnswerChoiceIntent choice => new(AnswerKind.Choice, Choice: choice.Response),
        _ => throw new NotSupportedException(intent.GetType().Name + " cannot be sent."),
    };

    public MatchIntent ToIntent()
    {
        bool known = Kind switch
        {
            AnswerKind.Action => Action != null && Active == null && Bench == null && Choice == null,
            AnswerKind.Opening => Action == null && Choice == null && Bench?.Contains(null!) != true,
            AnswerKind.Choice => Action == null && Active == null && Bench == null && Choice is not { ContextId: null }
                && Choice?.InstanceIds?.Contains(null!) != true && Counted(Choice?.Selected) && Counted(Choice?.Allocations),
            _ => false,
        };
        if (!known) throw new JsonException("Not an answer.");
        return Kind switch
        {
            AnswerKind.Action => new SelectActionIntent(new(Action!)),
            AnswerKind.Opening => new PlaceOpeningIntent(Active!, Bench == null ? default : [.. Bench]),
            _ => new AnswerChoiceIntent(Choice!),
        };
        static bool Counted(IEnumerable<ChoiceQuantity>? picks) => picks?.All(pick => pick.Id != null && pick.Count is >= 0 and <= 1000) != false;
    }
}

/// <summary>A <see cref="SeatUpdate"/> without what only means something in the program that made it (its <see cref="SessionId"/>).</summary>
internal sealed record WireUpdate(GameView View, IReadOnlyList<GameEvent> Events, [property: JsonRequired] int NextEventSequence, [property: JsonRequired] long Revision, WireDecision? Decision)
{
    public static WireUpdate Of(SeatUpdate update) => new(update.View, update.Events, update.NextEventSequence, update.Revision, update.Decision is not { } decision ? null
        : new(decision.Id, decision.Request.Kind, decision.Request.Legal, decision.Opening?.Candidates.Select(card => card.InstanceId).ToArray(), decision.Opening?.BenchLimit ?? 0,
            decision.Unavailable));

    /// <summary>The update as the guest's session <paramref name="session"/> hands it to its table. Refuses one that does not follow the update before it.</summary>
    public SeatUpdate ToUpdate(SessionId session, string playerId, int eventCount, long revision)
    {
        if (View?.Players == null || View.ViewerId != playerId || View.Players.Count != 2 || !View.Players.ContainsKey(playerId) || Events == null || Revision <= revision
            || NextEventSequence != eventCount + Events.Count || Events.Where((evt, index) => evt?.Seq != eventCount + index).Any())
            throw new InvalidDataException("The host's update does not follow the last one.");
        return new(View, Events, NextEventSequence, Decision is not { } decision ? null
            : new(new(session, decision.Id, playerId), new(decision.Kind, View, decision.Legal), decision.Opening is not { } cards ? null
                : new([.. cards.Select(id => View.Player(playerId).Hand.Single(card => card.InstanceId == id))], decision.BenchLimit)) { Unavailable = decision.Unavailable })
            { SessionId = session, Revision = Revision };
    }
}

internal sealed record WireDecision([property: JsonRequired] long Id, [property: JsonRequired] DecisionKind Kind, IReadOnlyList<PlayerAction> Legal, IReadOnlyList<string>? Opening, int BenchLimit,
    IReadOnlyList<UnavailableMove> Unavailable);

/// <summary>Messages as bytes: a 4-byte length, most significant byte first, then that much JSON.</summary>
internal static class Wire
{
    /// <summary>Both ends must speak the same one. Raise it when a message changes.</summary>
    public const int Protocol = 3;
    /// <summary>The longest message a guest may send: an answer is a few hundred bytes.</summary>
    public const int GuestLimit = 64 * 1024;
    /// <summary>The longest message a host may send: an update is about 6 KB.</summary>
    public const int HostLimit = 4 * 1024 * 1024;
    /// <summary>A message over its limit but no longer than this is read past. A length beyond it is not a message at all, and the connection ends.</summary>
    public const int SkipLimit = 16 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = MakeOptions();

    /// <summary>
    /// The serializer makes immutable collections with methods it looks up by name. The phone's release build leaves out what no code calls, so they are named here.
    /// PocketEngine.Client.TrimCheck runs the LAN tests on a framework trimmed like the phone's.
    /// </summary>
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(ImmutableArray))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(ImmutableDictionary))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(ImmutableHashSet))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(ImmutableList))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(ImmutableSortedDictionary))]
    private static JsonSerializerOptions MakeOptions() => new(ActionJson.Options) { Converters = { new EventJson(), new EventJson.OpenValue() } };

    public static byte[] Write<T>(T message)
    {
        using var buffer = new MemoryStream();
        buffer.Write(stackalloc byte[4]);
        JsonSerializer.Serialize(buffer, message, Options);
        var bytes = buffer.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes, bytes.Length - 4);
        return bytes;
    }

    /// <summary>Throws <see cref="JsonException"/> for text that is not one of these messages.</summary>
    public static T Read<T>(byte[] message) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(message, Options) ?? throw new JsonException("The message is empty."); }
        // The serializer's word for a message without a "type".
        catch (NotSupportedException error) { throw new JsonException("The message has no known type.", error); }
    }

    /// <summary>The next message; empty for one over the limit, which is read past; null when the other end closed the connection between two messages.</summary>
    public static async Task<byte[]?> ReceiveAsync(Stream connection, int limit, CancellationToken cancellation = default)
    {
        var header = new byte[4];
        int read = await connection.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, cancellation).ConfigureAwait(false);
        if (read == 0) return null;
        if (read < 4) throw new EndOfStreamException();
        uint length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length > SkipLimit) throw new InvalidDataException("The connection does not carry a match.");
        if (length <= limit)
        {
            var message = new byte[length];
            await connection.ReadExactlyAsync(message, cancellation).ConfigureAwait(false);
            return message;
        }
        var skipped = new byte[16 * 1024];
        for (int left = (int)length; left > 0; left -= Math.Min(left, skipped.Length))
            await connection.ReadExactlyAsync(skipped.AsMemory(0, Math.Min(left, skipped.Length)), cancellation).ConfigureAwait(false);
        return [];
    }
}
