using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// The effects that CHANGE what a Reaction is answering, for the events that fire before their outcome is settled (docs/reaction-schema.md, "Changing the outcome"). They exist only inside a
/// Reaction's `then`, on the event that can be changed: the loader refuses them anywhere else. They produce nothing and never ask anything, so a coin flip around them (`FlipCoins`) is all it
/// takes for "flip a coin; if heads, prevent that damage".
/// </summary>
internal static class InterceptEffects
{
    /// <summary>The events each of these primitives may answer. Each primitive declares its own (<see cref="EffectPrimitive.AnswersEvents"/>); the loader reads them from there.</summary>
    public static readonly string[] ReduceDamageEvents = { ReactionEvents.DamageIncoming };
    public static readonly string[] SurviveKnockoutEvents = { ReactionEvents.WouldBeKnockedOut };
    public static readonly string[] KnockoutPointsEvents = { ReactionEvents.KnockedOut, ReactionEvents.KnockedOutOpponent };
    public static readonly string[] KnockoutDestinationEvents = { ReactionEvents.KnockedOut };

    private static ReactionEdit EditOf(ResolutionContext ctx, string primitive, string[] events) =>
        ctx.TriggerEvent?.Edit ?? throw new InvalidOperationException($"{primitive} only works inside a Reaction on {string.Join(" / ", events)} (the loader refuses it anywhere else)");

    /// <summary>"This Pokemon takes -100 damage from that attack" (`amount: 100`) or "prevent that damage" (`amount: "all"`). Never below 0.</summary>
    public static EffectResult ReduceDamage(ResolutionContext ctx, EffectData effect)
    {
        var edit = EditOf(ctx, "ReduceDamage", ReduceDamageEvents);
        edit.Damage = effect.Amount?.IsKeyword("all") == true ? 0 : Math.Max(0, edit.Damage - EffectToolkit.IntOf(ctx, effect.Amount));
        return EffectResult.None;
    }

    /// <summary>"This Pokemon is not Knocked Out, and its remaining HP becomes 10": `amount` is the HP it is left with.</summary>
    public static EffectResult SurviveKnockout(ResolutionContext ctx, EffectData effect)
    {
        EditOf(ctx, "SurviveKnockout", SurviveKnockoutEvents).SurviveWithHp = Math.Max(1, EffectToolkit.IntOf(ctx, effect.Amount, 1));
        return EffectResult.None;
    }

    /// <summary>"Your opponent can't get any points for it" (`amount: "all"`) or "you get 1 more point" (`amount: 1`).</summary>
    public static EffectResult KnockoutPoints(ResolutionContext ctx, EffectData effect)
    {
        var edit = EditOf(ctx, "KnockoutPoints", KnockoutPointsEvents);
        if (effect.Amount?.IsKeyword("all") == true) edit.NoPoints = true;
        else edit.PointsDelta += effect.Amount?.Number is { } n ? (int)n : 0;
        return EffectResult.None;
    }

    /// <summary>"Put it into your hand instead of the discard pile" (`destination: "hand"`): the Pokemon this Reaction is on goes to its owner's hand when the Knockout is processed.</summary>
    public static EffectResult KnockoutDestination(ResolutionContext ctx, EffectData effect)
    {
        EditOf(ctx, "KnockoutDestination", KnockoutDestinationEvents).ToHand = true;
        return EffectResult.None;
    }

    public static void ValidateKnockoutDestination(EffectData e, string path, List<string> errors)
    {
        if (e.Destination?.Keyword != "hand") errors.Add($"{path}: KnockoutDestination needs `destination: \"hand\"` (the only place a Knocked Out Pokemon can go instead of the discard pile)");
    }

    public static void ValidateReduceDamage(EffectData e, string path, List<string> errors)
    {
        if (e.Amount?.IsKeyword("all") == true) return;
        if (e.Amount?.Number is not > 0) errors.Add($"{path}: ReduceDamage needs an `amount`: how much damage it takes off (a positive number; 100 is \"takes -100 damage\"), or \"all\" to prevent the damage");
    }

    public static void ValidateSurviveKnockout(EffectData e, string path, List<string> errors)
    {
        if (e.Amount?.Number is not >= 1) errors.Add($"{path}: SurviveKnockout needs an `amount`: the HP the Pokemon is left with (a number of at least 1)");
    }

    public static void ValidateKnockoutPoints(EffectData e, string path, List<string> errors)
    {
        if (e.Amount?.IsKeyword("all") == true) return;
        if (e.Amount?.Number is not { } n || n == 0 || n != Math.Floor(n)) errors.Add($"{path}: KnockoutPoints needs an `amount`: a whole number of points to add (1 is \"one more point\"; negative takes points off), or \"all\" for \"can't get any points\"");
    }
}
