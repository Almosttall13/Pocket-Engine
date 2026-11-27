using System.Collections.Immutable;

namespace PocketEngine.Presentation;

public enum ResponseStatus { Ok, Incomplete, Illegal }
public enum ResponseField { Response, OpeningActive, OpeningBench }
public sealed record ResponseValidation(ResponseStatus Status, string Code, ImmutableArray<MessageArgument> Arguments, MessageRef Message)
{
    public bool CanSubmit => Status == ResponseStatus.Ok;
    public ImmutableArray<ResponseField> Fields { get; init; } = [];
    public MessageRef FieldMessage => Status == ResponseStatus.Ok ? MessageRef.Empty
        : MessageRef.Create(Status == ResponseStatus.Incomplete ? "response.field.incomplete" : "response.field.illegal",
            new NestedMessageArgument("reason", Message));
}
