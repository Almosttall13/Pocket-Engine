namespace PocketEngine.Effects;

/// <summary>
/// What each primitive asks of a player when it pauses, as docs/effect-contract.md prints it. The pause table in that page is GENERATED from these rows
/// (<c>POCKET_UPDATE_DOCS=1</c> rewrites it), and DocsTests checks every registered primitive is in a row that agrees with its <c>MayPause</c>:
/// a new primitive that can pause adds its row here, and the page follows.
/// </summary>
internal static class PauseDocs
{
    public sealed record Row((string Name, string? Note)[] Primitives, bool CanPause, string Asks);

    /// <summary>Primitives with a note shown after the name, whether they can pause, and what they ask.</summary>
    public static readonly IReadOnlyList<Row> Rows = new Row[]
    {
        new(new (string, string?)[] { ("Damage", null), ("Heal", null), ("ApplyStatus", null), ("RemoveStatus", null), ("Reaction", null), ("DamageModifier", "instance-bound"), ("Denial", "Pokémon-bound"), ("DamagePrevention", "incoming"), ("EffectPrevention", null), ("CostModifier", null), ("RetreatCost", null), ("AttachTool", null) }, true, "which Pokémon (a `choose...` target)"),
        new(new (string, string?)[] { ("FlipCoins", null) }, true, "which Pokémon to pin - asked before the first coin"),
        new(new (string, string?)[] { ("AttachEnergy", null) }, true, "which Pokémon; from the discard pile also which Energy; with `distribution: \"playerChoice\"` how to divide"),
        new(new (string, string?)[] { ("EnergyDiscard", null), ("MoveEnergy", null) }, true, "which Energy (one decision; a chosen host or destination as well is rejected); with `distribution: \"playerChoice\"` how to divide one Energy type among the destination Pokémon"),
        new(new (string, string?)[] { ("Discard", null) }, true, "which cards / Pokémon / Tool (whatever the canonical target selects)"),
        new(new (string, string?)[] { ("Switch", null) }, true, "which Benched Pokémon replaces the Active (the controller or, e.g. Sabrina, the opponent)"),
        new(new (string, string?)[] { ("Search", null) }, true, "which cards to take, from the deck or the discard pile (legacy `instance` choice)"),
        new(new (string, string?)[] { ("EvolveFromDeck", null) }, true, "which Pokémon evolves (a `choose...` target); the evolution card itself is picked at random"),
        new(new (string, string?)[] { ("EvolveFromHand", null) }, true, "which Pokémon evolves (a `choose...` target); the card from the hand is the one that has been there longest if several fit"),
        new(new (string, string?)[] { ("ArrangeDeckTop", null) }, true, "the order of the top cards of the deck looked at, your own or your opponent's (legacy `order` choice, shown to the chooser only)"),
        new(new (string, string?)[] { ("LookAtDeck", "with `take`") }, true, "which of the cards looked at go into the hand (a legacy `instance` choice, shown to the chooser only)"),
        new(new (string, string?)[] { ("ChangeEnergyType", null) }, true, "which of the opponent's Active Pokémon's Energy to change, when it is chosen"),
        new(new (string, string?)[] { ("ShuffleIntoDeck", null) }, true, "which cards (a hand or discard-pile query) go back into the deck"),
        new(new (string, string?)[] { ("SwapWithDeck", null) }, true, "which card in the hand is sent back to the deck (the card drawn in its place is random)"),
        new(new (string, string?)[] { ("ReturnPokemon", null) }, true, "which Pokémon returns to the hand or deck (a `choose...` target)"),
        new(new (string, string?)[] { ("KnockOut", null) }, true, "which Pokémon is Knocked Out (a `choose...` target)"),
        new(new (string, string?)[] { ("Devolve", null) }, true, "which Pokémon devolves (a `choose...` target)"),
        new(new (string, string?)[] { ("CopyAttack", null) }, true, "which attack to use as this attack (`copyFrom: \"opponentHandAndDeck\"` picks at random and asks nobody)"),
        new(new (string, string?)[] { ("Choose", null) }, true, "which option, when two or more are on offer (a `mode` choice; the option's own effects may then ask, in a frame of their own)"),
        new(new (string, string?)[] { ("MoveDamage", null) }, true, "which Pokémon the damage comes from; the receiving Pokémon is fixed (a chosen one is rejected at load)"),
        new(new (string, string?)[] { ("PutOnBench", null) }, true, "which card (a `card` query, e.g. over a discard pile) goes onto the Bench"),
        new(new (string, string?)[] { ("Draw", null), ("ReturnTrainerToHand", null), ("KnockoutDestination", null), ("SearchRandom", null), ("TakeRandomFromOpponentDiscard", null), ("RevealDeck", null), ("VariableDamage", null), ("HpModifier", null), ("StatusDamageModifier", null), ("WeaknessMultiplier", null), ("EnergyMultiplier", null), ("CopySupporter", null), ("ForceNextCoin", null), ("EndTurn", null), ("CoinReroll", null), ("CoinModifier", null), ("ExtraRandomPick", null), ("CreateCard", null), ("RerollNextEnergy", null), ("ChangeNextEnergy", null), ("PreviousEvolutionAttacks", null), ("RevealHand", null), ("ShuffleHandIntoDeck", null), ("ShuffleDeck", null), ("ReduceDamage", null), ("SurviveKnockout", null), ("KnockoutPoints", null) }, false, "-"),
    };

    /// <summary>
    /// The rows worked out from the primitives' own <see cref="EffectPrimitive.PauseDoc"/>: primitives in table order, neighbours with the same `Asks` sharing a row, those that never pause
    /// (no `Asks`) in the last row. A primitive with no `PauseDoc` (registered from outside the engine) is not part of the page.
    /// </summary>
    public static IReadOnlyList<Row> RowsFrom(EffectRegistry registry)
    {
        var rows = new List<Row>();
        var ordered = registry.All.Where(p => p.PauseDoc != null).OrderBy(p => p.PauseDoc!.Order).ToList();
        for (int i = 0; i < ordered.Count;)
        {
            var asks = ordered[i].PauseDoc!.Asks;
            int j = i;
            while (j < ordered.Count && ordered[j].PauseDoc!.Asks == asks) j++;
            rows.Add(new(ordered.Skip(i).Take(j - i).Select(p => (p.Type, p.PauseDoc!.Note)).ToArray(), asks != null, asks ?? "-"));
            i = j;
        }
        return rows;
    }

    /// <summary>The markdown table, header first, from the static <see cref="Rows"/>.</summary>
    public static string Markdown() => Markdown(Rows);

    /// <summary>The markdown table, header first, from the primitives' own <see cref="EffectPrimitive.PauseDoc"/>.</summary>
    public static string Markdown(EffectRegistry registry) => Markdown(RowsFrom(registry));

    private static string Markdown(IEnumerable<Row> rows)
    {
        var lines = new List<string> { "| Primitive | Can pause? | What it asks |", "|---|---|---|" };
        foreach (var (primitives, canPause, asks) in rows)
            lines.Add($"| {string.Join(", ", primitives.Select(p => p.Note == null ? $"`{p.Name}`" : $"`{p.Name}` ({p.Note})"))} | {(canPause ? "yes" : "no")} | {asks} |");
        return string.Join("\n", lines);
    }
}
