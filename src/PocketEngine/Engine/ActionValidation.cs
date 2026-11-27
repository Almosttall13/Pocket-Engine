using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace PocketEngine.Engine;

public enum ValidationStatus { Ok, Incomplete, Illegal }
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ValidationNumber), "number")]
[JsonDerivedType(typeof(ValidationText), "text")]
public abstract record ValidationArgument(string Name);
public sealed record ValidationNumber(string Name, long Value) : ValidationArgument(Name);
public sealed record ValidationText(string Name, string Value) : ValidationArgument(Name);

/// <summary>Culture-independent protocol data. Diagnostic prose is deliberately absent.</summary>
public sealed record ActionValidation(ValidationStatus Status, string Code, ImmutableArray<ValidationArgument> Arguments)
{
    public static ActionValidation Ok { get; } = new(ValidationStatus.Ok, "response.ok", []);
    public static ActionValidation Incomplete(string code, params ValidationArgument[] arguments) => new(ValidationStatus.Incomplete, code, [.. arguments]);
    public static ActionValidation Illegal(string code, params ValidationArgument[] arguments) => new(ValidationStatus.Illegal, code, [.. arguments]);
}

public sealed partial class RulesEngine
{
    /// <summary>Runs the same admission as submission, scoped to a viewer; never resolves an effect or consumes RNG.</summary>
    public ActionValidation DryRun(string viewerId, Actions.PlayerAction? draft)
    {
        RequireGame();
        if (string.IsNullOrEmpty(viewerId) || !State.Players.ContainsKey(viewerId)) return ActionValidation.Illegal("response.viewer");
        if (IsFaulted) return ActionValidation.Illegal("response.faulted");
        if (draft == null) return ActionValidation.Incomplete("response.required");
        if (draft.PlayerId != viewerId) return ActionValidation.Illegal("response.viewer");
        return Admit(draft)?.Validation ?? ActionValidation.Ok;
    }
}
