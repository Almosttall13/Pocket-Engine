namespace PocketEngine.Engine;

public sealed class RuleViolation : Exception
{
    public string Code { get; }

    /// <summary>When one refusal has several causes (a deck with three problems), each of them; empty otherwise. The message joins them.</summary>
    public IReadOnlyList<string> Details { get; init; } = Array.Empty<string>();

    public RuleViolation(string message, string code = "RULE_VIOLATION") : base(message)
    {
        Code = code;
    }
}
