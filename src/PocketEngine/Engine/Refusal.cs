namespace PocketEngine.Engine;

/// <summary>
/// Why an action is not legal: the answer admission gives instead of throwing. Every <c>Admit*</c> method returns one (null: legal), so "may this be done?"
/// is a plain question - <see cref="RulesEngine.PerformAction"/> turns the answer into a <see cref="RuleViolation"/>, the legal-action generator keeps the
/// candidates for which it is null, and <see cref="RulesEngine.WouldAdmit"/> reports it. There is exactly one set of checks behind all three.
/// </summary>
public sealed class Refusal
{
    public string Code { get; }
    public string Message { get; }
    /// <summary>Structured protocol result. Message/ToString remain legacy English diagnostics only.</summary>
    private readonly ActionValidation? _validation;
    public ActionValidation Validation { get => _validation ?? ActionValidation.Illegal(Code); init => _validation = value; }
    /// <summary>When one refusal has several causes (a deck with three problems), each of them; empty otherwise.</summary>
    public IReadOnlyList<string> Details { get; init; } = Array.Empty<string>();

    public Refusal(string message, string code = "RULE_VIOLATION", ActionValidation? validation = null)
    { Message = message; Code = code; _validation = validation; }

    public RuleViolation ToException() => new(Message, Code) { Details = Details };
    public override string ToString() => $"{Code}: {Message}";
}
