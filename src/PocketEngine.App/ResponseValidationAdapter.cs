using PocketEngine.Engine;
using PocketEngine.Actions;
using PocketEngine.App.Presentation;

namespace PocketEngine.App;

internal static class ResponseValidationAdapter
{
    internal static ResponseValidation ToView(ActionValidation result)
    {
        var status = result.Status switch
        {
            ValidationStatus.Ok => ResponseStatus.Ok,
            ValidationStatus.Incomplete => ResponseStatus.Incomplete,
            ValidationStatus.Illegal => ResponseStatus.Illegal,
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        };
        var arguments = result.Arguments.Select<ValidationArgument, MessageArgument>(argument => argument switch
        {
            ValidationNumber number => new NumberArgument(number.Name, number.Value),
            ValidationText text => new TextArgument(text.Name, text.Value),
            _ => throw new ArgumentOutOfRangeException(nameof(result)),
        }).ToArray();
        var key = result.Code switch
        {
            "response.ok" => "empty",
            "response.required" or "response.active.required" or "response.bench.required" or "response.energy.required"
                or "response.bounds" or "response.allocation.remaining" or "response.allocation.invalid"
                or "response.context" or "response.viewer" or "response.selection" or "response.option" or "response.duplicate"
                or "response.bench.limit" or "response.card" or "response.basic.required" => result.Code,
            _ => status == ResponseStatus.Incomplete ? "response.required" : "response.illegal.general",
        };
        return new(status, result.Code, [.. arguments], MessageRef.Create(key, key == result.Code ? arguments : []))
        {
            // Presentation routing of an engine result only; no rule or draft-completeness checks.
            Fields = status == ResponseStatus.Ok ? [] : result.Code switch
            {
                "response.active.required" => [ResponseField.OpeningActive],
                "response.bench.required" or "response.bench.limit" => [ResponseField.OpeningBench],
                "response.duplicate" or "response.card" or "response.basic.required" => [ResponseField.OpeningActive, ResponseField.OpeningBench],
                _ => [ResponseField.Response],
            },
        };
    }

    internal static PlayerAction? Action(string viewer, MatchIntent? intent) => intent switch
    {
        PlaceOpeningIntent placement => new SetupPlacementAction(viewer, placement.ActiveId, placement.BenchIds.IsDefault ? null! : placement.BenchIds),
        AnswerChoiceIntent answer => new SubmitChoiceAction(viewer, answer.Response == null ? null! : PresentationAdapter.ToEngine(answer.Response)),
        _ => null,
    };

    internal static DecisionRefusal Refusal(ActionValidation validation)
    {
        var result = ToView(validation);
        var resolver = new EnglishTextResolver(System.Globalization.CultureInfo.InvariantCulture);
        return new(resolver.Resolve(result.Message)) { MessageReference = result.Message, Validation = result };
    }
}
