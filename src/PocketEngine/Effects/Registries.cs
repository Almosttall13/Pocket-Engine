namespace PocketEngine.Effects;

/// <summary>
/// Everything a game's rules vocabulary is made of that can be extended: effect primitives, predicate checks, denial kinds and measures.
/// ONE instance belongs to one <see cref="PocketEngine.Model.CardDatabase"/> (and so to the engines that play it), created with the built-ins in it.
/// Registering something in one database's registries never reaches another: tests (and mods) that add a primitive no longer leak it into every engine in the process.
/// </summary>
public sealed class Registries
{
    public DenialRegistry Denials { get; }
    public MeasureRegistry Measures { get; }
    public PredicateRegistry Predicates { get; }
    public EffectRegistry Effects { get; }

    /// <summary>The card tags a Pokemon may carry (data/vocabulary/tags.json). Replaced by <see cref="CardDatabase.FromDirectory"/> when a vocabulary file sits next to the cards.</summary>
    public TagVocabulary Tags { get; set; } = TagVocabulary.Default;

    public Registries()
    {
        Denials = new DenialRegistry();
        Measures = new MeasureRegistry();
        Predicates = new PredicateRegistry(BuiltInChecks.All(this));
        Effects = new EffectRegistry(BuiltInPrimitives.All(this));
    }
}
