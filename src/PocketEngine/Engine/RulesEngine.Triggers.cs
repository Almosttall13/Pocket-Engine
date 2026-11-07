namespace PocketEngine.Engine;

public sealed partial class RulesEngine
{
    /// <summary>The choice kind a yes/no question uses (a triggered ability's offer, "flip again?"). Answered with the option "yes" or "no". The offer itself is <see cref="AbilityResolver"/>'s.</summary>
    public const string ConfirmKind = "confirm";
    public const string ConfirmYes = "yes", ConfirmNo = "no";
}
