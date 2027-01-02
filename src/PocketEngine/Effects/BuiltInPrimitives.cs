using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// The built-in effect primitives, each registered with the answers the engine needs to ask about it (see EffectPrimitive).
/// This table is the ONLY place a primitive's name is tied to its behaviour, its attack timing, its passive support and its
/// load-time validation - RulesEngine, the loader and Modifiers all ask the registry rather than switching on type names.
/// </summary>
internal static class BuiltInPrimitives
{
    private static EffectPrimitive Plain(string type, Func<ResolutionContext, EffectData, EffectResult> execute,
        Action<EffectData, string, List<string>>? validate = null, bool mayPause = false, Func<EffectData, bool>? asks = null, ResultKinds? produces = null,
        string[]? answersEvents = null, CopyKind copies = CopyKind.None, Func<EffectData, string?>? dependentChoices = null, Func<ResolutionContext, EffectData, bool>? canResolve = null, string[]? reads = null, PauseDocEntry? pauseDoc = null, Func<EffectData, AttackPhase>? phaseOf = null, bool countsOnTarget = false) =>
        new() { CountsOnTarget = countsOnTarget, PhaseOf = phaseOf, PauseDoc = pauseDoc, Reads = reads, CanResolve = canResolve, Type = type, Execute = execute, Validate = validate, MayPause = mayPause, AsksPlayer = asks, Produces = produces, AnswersEvents = answersEvents, Copies = copies, DependentChoices = dependentChoices };

    /// <summary>
    /// A deck search moves the cards it finds to `destination` ("hand" or "bench"); a destination it does not know would take the card out of the deck and put it
    /// nowhere. Its `filter` keys are the ones in <see cref="FilterVocabulary"/>, with values from the same vocabularies as a query filter: an unknown key would be ignored, which
    /// reads as "any card", so it is refused here.
    /// </summary>
    private static void ValidateSearch(EffectData e, string path, List<string> errors)
    {
        if (e.Source is not (null or "deck" or "discard")) errors.Add($"{path}: {e.Type} reads its `source` from 'deck' (the default) or 'discard' (got '{e.Source}')");
        var dest = e.Destination;
        if (dest == null || dest.IsRef || dest.Spec != null || dest.Keyword is not ("hand" or "bench"))
            errors.Add($"{path}: {e.Type} needs `destination` 'hand' or 'bench' (got {(dest == null ? "none" : dest.IsRef || dest.Spec != null ? "a target object" : $"'{dest.Keyword}'")})");
        errors.AddRange(FilterVocabulary.Problems(e.Filter, path));
        // A search always reads the acting player's own deck or discard pile. An opponent-side `target` used to be ignored (the card read MY pile: Thieving Machine took my own Item); it is refused now.
        // Taking a card out of the opponent's discard pile into your hand is a change of owner, which the card register does not allow yet (docs/trainer-coverage-plan.md, G9).
        if (e.Target != null && EffectTargets.SideOf(e.Target, "self") == "opponent")
            errors.Add($"{path}: {e.Type} reads only your own deck or discard pile; an opponent-side `target` would be ignored, so it is refused (to take a random card from the opponent's discard pile use TakeRandomFromOpponentDiscard)");
    }

    /// <summary>LookAtDeck: `count` is at least 1; sorting what is seen needs a `filter` and `destination: "hand"`; `remainder` is "bottom", "shuffle" or omitted; "shuffle" works with `take` or with a `filter`.</summary>
    private static void ValidateLookAtDeck(EffectData e, string path, List<string> errors)
    {
        if (e.Count is < 1) errors.Add($"{path}: LookAtDeck needs a `count` of at least 1");
        if (e.Take != null)
        {
            if (e.Take < 1) errors.Add($"{path}: LookAtDeck `take` is at least 1");
            if (e.Destination?.Keyword != "hand") errors.Add($"{path}: a LookAtDeck with `take` puts the cards into `destination` 'hand'");
            if (e.Filter is { Count: > 0 }) errors.Add($"{path}: `take` (the player chooses) and `filter` (the engine sorts) cannot be combined");
            return;
        }
        bool sorts = e.Filter is { Count: > 0 };
        if (sorts && e.Destination?.Keyword != "hand") errors.Add($"{path}: a LookAtDeck with a `filter` moves the matches to `destination` 'hand'");
        if (!sorts && (e.Destination != null || e.Remainder != null)) errors.Add($"{path}: `destination` / `remainder` only apply to a LookAtDeck with a `filter`");
        errors.AddRange(FilterVocabulary.Problems(e.Filter, path, new[] { "cardType", "stage", "type", "name", "hasAttack" }));
    }

    public static IEnumerable<EffectPrimitive> All(Registries reg)
    {
        yield return Plain("Damage", DamageEffects.Damage, (e, path, errors) =>
        {
            if (e.Amount?.Number == null) errors.Add($"{path}: Damage needs a numeric `amount`");
            // Only what is counted on the Pokemon that is hit; "more damage for each ..." of anything else is a VariableDamage.
            if (e.Per is { } per && (per.Subject != EffectPer.TargetSubject || per.Ref != null || per.Filter is { Count: > 0 }))
                errors.Add($"{path}.per: a Damage counts something on the Pokemon it hits, written {{\"subject\": \"{EffectPer.TargetSubject}\", \"count\": ...}} with no `ref` or `filter`");
        }, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "amount", "per", "target", "chance" },
            pauseDoc: new(1, "which Pokémon (a `choose...` target)"), countsOnTarget: true);
        yield return Plain("Heal", DamageEffects.Heal, (e, path, errors) =>
        {
            // Without an amount a Heal loads and heals nothing (the runtime reads it as 0), which is never what a card means. (`amount: 0` is how a selection-only step is written.)
            if (e.Amount == null || (e.Amount.Number == null && !e.Amount.IsComputed)) errors.Add($"{path}: Heal needs an `amount`: a number, a reference to an earlier result ({{\"ref\": id, \"of\": \"count\"}}), a measure or an arithmetic expression");
        }, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "amount", "target", "filter", "chance" },
            pauseDoc: new(2, "which Pokémon (a `choose...` target)")); // Count: the damage actually healed (0 when there was none to heal)
        yield return Plain("ApplyStatus", DamageEffects.ApplyStatus, (e, path, errors) =>
        {
            if (e.Pick is not (null or "random")) errors.Add($"{path}: ApplyStatus `pick` can only be \"random\" (got '{e.Pick}')");
            else if (e.Pick == "random") { if (e.Status != null) errors.Add($"{path}: `status` names the condition; with `pick: \"random\"` list the ones to choose from in `statuses` (or leave it out for all five)"); }
            else if (e.Status is null) errors.Add($"{path}: ApplyStatus needs a `status` (or `pick: \"random\"` with an optional list of `statuses`)");
            if (e.Pick != "random" && e.Statuses != null) errors.Add($"{path}: `statuses` only applies with `pick: \"random\"`");
            if (e.RecoveryCoins != null && (e.Status != StatusCondition.Asleep || e.RecoveryCoins is < 2 or > 10)) errors.Add($"{path}: `recoveryCoins` (2 to 10) only goes with `status: \"asleep\"`; one coin is the default");
            if (e.PoisonDamage != null && (e.Status != StatusCondition.Poisoned || e.PoisonDamage is < 10 or > 200 || e.PoisonDamage % 10 != 0)) errors.Add($"{path}: `poisonDamage` (10 to 200, a multiple of 10) only goes with `status: \"poisoned\"`; the ruleset's amount is the default");
        }, mayPause: true, produces: ResultKinds.Targets,
            reads: new[] { "target", "status", "statuses", "pick", "recoveryCoins", "poisonDamage", "chance" },
            pauseDoc: new(3, "which Pokémon (a `choose...` target)"));
        yield return Plain("RemoveStatus", DamageEffects.RemoveStatus, (e, path, errors) =>
        {
            if (e.Pick is not (null or "random")) errors.Add($"{path}: RemoveStatus `pick` can only be \"random\" (got '{e.Pick}')");
            else if (e.Pick == "random" && e.Status != null) errors.Add($"{path}: `pick: \"random\"` removes one of the conditions the Pokemon has; leave `status` out (it names the one condition to remove)");
        }, mayPause: true, produces: ResultKinds.Targets,
            reads: new[] { "target", "status", "pick" },
            pauseDoc: new(4, "which Pokémon (a `choose...` target)"));
        yield return Plain("Draw", CardEffects.Draw, (e, path, errors) =>
        {
            // Without either, a Draw loads and draws nothing (the runtime reads the missing amount as 0).
            if (e.Amount == null && e.Per == null) errors.Add($"{path}: Draw needs an `amount` (a number, a reference or an arithmetic expression) or a `per` to scale");
            else if (e.Amount?.Keyword != null) errors.Add($"{path}: Draw's `amount` is a number, not the word '{e.Amount.Keyword}'");
        }, produces: ResultKinds.Count,
            reads: new[] { "amount", "per", "target" },
            pauseDoc: new(35));
        yield return Plain("Search", CardEffects.Search, ValidateSearch, mayPause: true, asks: _ => true, produces: ResultKinds.Count,
            reads: new[] { "count", "destination", "filter", "source", "target" },
            pauseDoc: new(19, "which cards to take, from the deck or the discard pile (legacy `instance` choice)"));
        yield return Plain("SearchRandom", CardEffects.SearchRandom, ValidateSearch, produces: ResultKinds.Count,
            reads: new[] { "count", "destination", "filter", "source", "target" },
            pauseDoc: new(38));
        yield return Plain("TakeRandomFromOpponentDiscard", CardEffects.TakeRandomFromOpponentDiscard, (e, path, errors) =>
        {
            // The card taken is one random card; there is nothing to aim, count or place. `filter` says which cards may be taken.
            errors.AddRange(FilterVocabulary.Problems(e.Filter, path));
            if (e.Count is { } n && n != 1) errors.Add($"{path}: TakeRandomFromOpponentDiscard takes exactly one card; leave out `count`");
        }, produces: ResultKinds.Count, canResolve: CardEffects.TakeRandomFromOpponentDiscardCanResolve,
            reads: new[] { "count", "filter" },
            pauseDoc: new(39));
        yield return new EffectPrimitive
        {
            Type = "AttachEnergy", PauseDoc = new(14, "which Pokémon; from the discard pile also which Energy; with `distribution: \"playerChoice\"` how to divide"), FilterIsPokemonChecks = true, Reads = new[] { "amount", "target", "energyType", "source", "filter", "distribution", "pool", "differentTypes", "perRecipient" }, Produces = ResultKinds.Targets | ResultKinds.Count, Execute = EnergyEffects.AttachEnergy,
            Validate = (e, path, errors) =>
            {
                // Without an `energyType` there is nothing to attach (the runtime quietly does nothing). A type, or a keyword: "any" lets whoever plays the card name the type.
                if (e.DifferentTypes == true)
                {
                    if (e.Source != "discardPile") errors.Add($"{path}: `differentTypes` takes Energy out of the Energy Discard Pile, so it needs `source: \"discardPile\"`");
                    if (e.Distribution != null) errors.Add($"{path}: `differentTypes` already lets the player divide the Energy among the Pokemon; drop the `distribution`");
                    if (e.EnergyType is { IsAny: false }) errors.Add($"{path}: `differentTypes` picks the types from the pile, so `energyType` is left out (or \"any\")");
                    if (e.Amount?.Number is not { } n || n < 1 || n != Math.Floor(n)) errors.Add($"{path}: `differentTypes` needs `amount`, the most types to attach (a whole number, 1 or more)");
                    return;
                }
                if (e.EnergyType == null) errors.Add($"{path}: AttachEnergy needs an `energyType` (an Energy type such as \"fire\", or \"any\")");
                if (e.PerRecipient != null && (e.Distribution != Distribution.PlayerChoice || e.PerRecipient < 1)) errors.Add($"{path}: `perRecipient` (1 or more) only goes with `distribution: \"playerChoice\"`");
                // The divided form makes new Energy (from the Energy Zone); it never takes any out of the discard pile, so with `source: "discardPile"` the pile would stay full and the Energy would be created from nothing.
                if (e.Distribution != null && e.Source == "discardPile")
                    errors.Add($"{path}: a `distribution` attaches new Energy and does not take it out of the Energy Discard Pile (the pile would keep it): use `source: \"energyZone\"`, or drop the `distribution` to attach from the pile to one Pokemon");
            }, MayPause = true, AsksPlayer = PauseAnalysis.AttachEnergyAsks, CanResolve = EnergyEffects.AttachEnergyCanResolve, DependentChoices = PauseAnalysis.AttachEnergyDependentChoices,
        };
        yield return Plain("EnergyDiscard", EnergyEffects.EnergyDiscard, (e, path, errors) =>
        {
            // Left out, the runtime does not discard "nothing": it selects ALL the Energy attached. A card that discards some Energy says which kind (`"any"` / `"all"` when it truly means any).
            if (EffectToolkit.NamesNoEnergy(e)) errors.Add($"{path}: EnergyDiscard needs an `energyType` (a type such as \"fire\", or \"any\" / \"all\" / \"random\") or a list of `energyTypes`");
        }, mayPause: true, asks: PauseAnalysis.EnergyDiscardAsks, produces: ResultKinds.Targets | ResultKinds.Count, dependentChoices: PauseAnalysis.EnergyDiscardDependentChoices,
            reads: new[] { "target", "energyType", "amount" },
            pauseDoc: new(15, "which Energy (one decision; a chosen host or destination as well is rejected); with `distribution: \"playerChoice\"` how to divide one Energy type among the destination Pokémon"));
        yield return new EffectPrimitive
        {
            Type = "CoinModifier", PauseDoc = new(50), Produces = ResultKinds.None,
            Execute = (_, e) => throw new InvalidOperationException("CoinModifier is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.CoinCount,
            Validate = (e, path, errors) =>
            {
                if (string.IsNullOrWhiteSpace(e.Attack)) errors.Add($"{path}: CoinModifier needs `attack`, the English name of the attack whose coins it adds to");
                if (e.Amount?.Number is not { } n || n < 1 || n != Math.Floor(n)) errors.Add($"{path}: CoinModifier needs `amount`, a whole number of extra coins (1 or more)");
            },
        };
        yield return Plain("ExtraRandomPick", StandingEffects.ExtraRandomPick, (e, path, errors) =>
        {
            if (string.IsNullOrWhiteSpace(e.AttackId)) errors.Add($"{path}: ExtraRandomPick needs `attackId`, the attack whose random pick it adds to");
            if (e.Amount?.Number is not { } n || n < 1 || n != Math.Floor(n)) errors.Add($"{path}: ExtraRandomPick needs `amount`, a whole number of extra picks (1 or more)");
            if (e.Duration != null && e.Duration != Duration.ThisTurn) errors.Add($"{path}: ExtraRandomPick lasts this turn; `duration` can only be \"thisTurn\"");
        }, produces: ResultKinds.None,
            reads: new[] { "amount", "attackId", "duration" },
            pauseDoc: new(51));
        yield return new EffectPrimitive
        {
            Type = "CreateCard", PauseDoc = new(52), Reads = new[] { "card", "tag", "destination", "target" }, Execute = CardEffects.CreateCard, CanResolve = CardEffects.CreateCardCanResolve, Produces = ResultKinds.Count,
            Validate = (e, path, errors) =>
            {
                if (string.IsNullOrWhiteSpace(e.Card)) errors.Add($"{path}: CreateCard needs `card`, the name of the card to make");
                if (e.Tag != CardTag.Rental) errors.Add($"{path}: CreateCard needs `tag`: \"rental\" (a card made from outside the game is a rental card)");
                if (e.Destination != null && e.Destination.Keyword != "hand") errors.Add($"{path}: CreateCard puts the card into the hand; `destination` can only be \"hand\"");
                if (EffectTargets.SideOf(e.Target, "self") != "self") errors.Add($"{path}: CreateCard makes the card for the player who plays it; `target` can only be \"self\"");
            },
        };
        yield return Plain("ChangeEnergyType", EnergyEffects.ChangeEnergyType, mayPause: true, asks: e => PauseAnalysis.Chooses(e.Target, "activeOpponent"), produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "target" },
            pauseDoc: new(24, "which of the opponent's Active Pokémon's Energy to change, when it is chosen"));
        yield return Plain("ForceNextCoin", FlowEffects.ForceNextCoin, produces: ResultKinds.None,
            reads: Array.Empty<string>(),
            pauseDoc: new(47));
        yield return new EffectPrimitive { Type = "ReturnTrainerToHand", PauseDoc = new(36), Reads = Array.Empty<string>(), Execute = (ctx, _) => { ctx.Outcome.TrainerToHand = true; return EffectResult.None; }, Produces = ResultKinds.None };
        // "Your turn ends." (Kiawe, and Giratina ex's Ability). A marker: it does nothing where it stands, and the Trainer's or the Ability's follow-up ends the turn when the rest is done.
        yield return new EffectPrimitive
        {
            Type = "EndTurn", PauseDoc = new(48), Reads = Array.Empty<string>(), Execute = (_, _) => EffectResult.None, Produces = ResultKinds.None, EndsTurn = true,
            Validate = (e, path, errors) =>
            {
                if (e.Condition != null) errors.Add($"{path}: EndTurn must be unconditional");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "CoinReroll", PauseDoc = new(49), Produces = ResultKinds.None,
            // Read live by FlowEffects.FlipCoins whenever its owner flips coins; there is nothing to "run".
            Execute = (_, e) => throw new InvalidOperationException("CoinReroll is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.CoinReroll,
            Validate = (e, path, errors) =>
            {
                if (e.Source is not ("attack" or "trainer")) errors.Add($"{path}: CoinReroll needs `source`: 'attack' (the coins of an attack - Victini) or 'trainer' (the coins of a Trainer card - Gholdengo)");
                if (e.EnergyTypes != null && e.Source != "attack") errors.Add($"{path}: `energyTypes` (the type of the Pokemon whose attack it is) only goes with source 'attack'");
                if (e.Binding is { } b && !Enum.IsDefined(b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'");
            },
        };
        yield return new EffectPrimitive { Type = "RerollNextEnergy", PauseDoc = new(53), Reads = Array.Empty<string>(), Execute = EnergyEffects.RerollNextEnergy, CanResolve = EnergyEffects.RerollNextEnergyCanResolve, Produces = ResultKinds.None };
        yield return Plain("ChangeNextEnergy", EnergyEffects.ChangeNextEnergy, produces: ResultKinds.None,
            reads: new[] { "target", "energyTypes" },
            pauseDoc: new(54));
        yield return Plain("CopySupporter", CardEffects.CopySupporter, (e, path, errors) =>
        {
            if (e.Source is not ("opponentDeck" or "opponentHand")) errors.Add($"{path}: CopySupporter needs `source`: 'opponentDeck' (Penny) or 'opponentHand' (Smeargle)");
        }, produces: ResultKinds.None, copies: CopyKind.Supporter,
            reads: new[] { "source" },
            pauseDoc: new(46));
        yield return new EffectPrimitive
        {
            Type = "Choose", PauseDoc = new(32, "which option, when two or more are on offer (a `mode` choice; the option's own effects may then ask, in a frame of their own)"), Reads = new[] { "options" }, Produces = ResultKinds.None, Execute = FlowEffects.Choose, MayPause = true, ChoosesOption = true,
            // It asks only when two or more options are on offer, which depends on the board; it is a question the engine can raise in an Item or Supporter, never inside a branch (the loader checks).
            AsksPlayer = e => (e.Options?.Count ?? 0) > 1,
            Validate = (e, path, errors) =>
            {
                if (e.Options is not { Count: >= 2 and <= 4 }) { errors.Add($"{path}: Choose needs 2 to 4 `options` (a card with one option has nothing to choose)"); return; }
                var seen = new HashSet<string>();
                for (int k = 0; k < e.Options.Count; k++)
                {
                    var o = e.Options[k]; var op = $"{path}.options[{k}]";
                    if (string.IsNullOrWhiteSpace(o.Id) || !System.Text.RegularExpressions.Regex.IsMatch(o.Id, "^[A-Za-z][A-Za-z0-9_-]*$")) errors.Add($"{op}: an option needs an `id` of letters, digits, '_' or '-' (it names the option in the log and the save)");
                    else if (!seen.Add(o.Id)) errors.Add($"{op}: duplicate option id '{o.Id}'");
                    if (o.Label == null || string.IsNullOrWhiteSpace(o.Label.English)) errors.Add($"{op}: an option needs a `label` (the text a client shows the player)");
                }
                // An option with no effects is the "decline" of a "you may" (Rotom Dex: "you may shuffle your deck"): it is allowed, but at least one option must DO something.
                if (e.Options.All(o => o.Effects.Count == 0)) errors.Add($"{path}: Choose needs at least one option with an effect (an option with no effects is the choice to do nothing)");
            },
        };
        yield return Plain("ShuffleIntoDeck", CardEffects.ShuffleIntoDeck, (e, path, errors) =>
        {
            if (e.Target?.Spec == null) errors.Add($"{path}: ShuffleIntoDeck needs a canonical `target` ({{\"query\": ..., \"selection\": ...}}) selecting cards in a hand or discard pile, or Pokemon Tools in play, as Discard does");
        }, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "target", "public", "beforeDamage" },
            phaseOf: e => e.BeforeDamage == true ? AttackPhase.PreDamage : AttackPhase.Immediate,
            pauseDoc: new(25, "which cards (a hand or discard-pile query, or Pokémon Tools in play) go back into the deck"));
        yield return Plain("SwapWithDeck", CardEffects.SwapWithDeck, (e, path, errors) =>
        {
            if (e.Target?.Spec == null) errors.Add($"{path}: SwapWithDeck needs a canonical `target` ({{\"query\": ..., \"selection\": ...}}) choosing the card in your hand to send, as ShuffleIntoDeck does");
            errors.AddRange(FilterVocabulary.Problems(e.Filter, path));
        }, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "filter", "target" },
            pauseDoc: new(26, "which card in the hand is sent back to the deck (the card drawn in its place is random)"));
        yield return Plain("Discard", CardEffects.Discard, (e, path, errors) =>
        {
            // The runtime reads the canonical form only: a bare keyword or a reference would throw when the card is played.
            if (e.Target?.Spec == null) errors.Add($"{path}: Discard needs a canonical `target` ({{\"type\": \"self\"}} or {{\"query\": ..., \"selection\": ...}}, targeting-schema section 5), not a keyword or a reference");
            // `destination: "hand"` returns Tools to their owner's hand (Elesa); nothing else can be "returned" by a Discard.
            if (e.Destination != null && (e.Destination.Keyword != "hand" || e.Target?.Spec is not QueryTarget { Query: { Entity: "tool", AlsoEntities.Count: 0 } }))
                errors.Add($"{path}: Discard reads `destination` only as \"hand\" over a query whose `entity` is \"tool\" (return Pokemon Tools to their owner's hand)");
        }, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "target", "filter", "destination", "beforeDamage" },
            phaseOf: e => e.BeforeDamage == true ? AttackPhase.PreDamage : AttackPhase.Immediate,
            pauseDoc: new(17, "which cards / Pokémon / Tool (whatever the canonical target selects)"));
        yield return new EffectPrimitive { Type = "MoveEnergy", PauseDoc = new(16, "which Energy (one decision; a chosen host or destination as well is rejected); with `distribution: \"playerChoice\"` how to divide one Energy type among the destination Pokémon"), FilterIsPokemonChecks = true, Reads = new[] { "amount", "source", "target", "destination", "energyType", "energyTypes", "filter", "distribution", "pool", "perRecipient" }, ValidatesOwnPool = true, Produces = ResultKinds.Targets | ResultKinds.Count, SourceMayBeReference = true, Execute = EnergyEffects.MoveEnergy, MayPause = true, AsksPlayer = PauseAnalysis.MoveEnergyAsks, DependentChoices = PauseAnalysis.MoveEnergyDependentChoices, Validate = ValidateMoveEnergy, CanResolve = EnergyEffects.MoveEnergyCanResolve };
        yield return Plain("AttachTool", CardEffects.AttachTool, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "target" },
            pauseDoc: new(12, "which Pokémon (a `choose...` target)"));
        yield return new EffectPrimitive
        {
            Type = "HpModifier", PauseDoc = new(42), Produces = ResultKinds.None,
            // Read live whenever a Pokemon's HP is needed; there is nothing to "run" (Giant Cape).
            Execute = (_, e) => throw new InvalidOperationException("HpModifier is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.MaxHp,
            Validate = (e, path, errors) =>
            {
                if (e.Amount?.Number == null) errors.Add($"{path}: HpModifier needs a numeric `amount` (+20 for Giant Cape)");
                // Read for the Pokemon that has it, every time anything asks what HP it has: the Energy on it can be counted there, a number that itself depends on HP could not.
                if (e.Per is { } per && (per is not { Ref: null, Subject: "self", Count: "energyAttached" } || e.Binding is not (null or Binding.Instance)))
                    errors.Add($"{path}.per: an HpModifier counts the Energy on its own Pokemon, {{\"subject\": \"self\", \"count\": \"energyAttached\"}} (with a `filter` for the type), and only without a wider `binding`");
                if (e.Binding is { } _b && !Enum.IsDefined(_b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "StatusDamageModifier", PauseDoc = new(43), Reads = new[] { "amount", "binding", "status" }, Produces = ResultKinds.None,
            // Read live when the Checkup deals Poison or Burn damage; there is nothing to "run" (Nihilego's More Poison).
            Execute = (_, e) => throw new InvalidOperationException("StatusDamageModifier is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.StatusDamage,
            Validate = (e, path, errors) =>
            {
                if (e.Amount?.Number == null) errors.Add($"{path}: StatusDamageModifier needs a numeric `amount` (+10 for More Poison)");
                if (e.Status is not (StatusCondition.Poisoned or StatusCondition.Burned)) errors.Add($"{path}: StatusDamageModifier needs `status` \"poisoned\" or \"burned\": the two Special Conditions that deal damage");
                if (e.Binding is { } _b && !Enum.IsDefined(_b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "EarlyEvolution", PauseDoc = new(62), Reads = new[] { "binding" }, Produces = ResultKinds.None,
            // Read live by Legality.EvolveBlockReason when a Pokemon is about to evolve from the hand; there is nothing to "run" (Eevee's Boosted Evolution).
            Execute = (_, e) => throw new InvalidOperationException("EarlyEvolution is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.EarlyEvolution,
            Validate = (e, path, errors) =>
            {
                if (e.Binding is { } _b && _b != Binding.Instance) errors.Add($"{path}: EarlyEvolution is about the Pokemon that has the Ability; `binding` must be 'instance' or omitted");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "ToolSlots", PauseDoc = new(65), Reads = new[] { "amount", "binding" }, Produces = ResultKinds.None,
            // Read live whenever a Tool is about to be attached; there is nothing to "run" (Revavroom's Dual Customization).
            Execute = (_, e) => throw new InvalidOperationException("ToolSlots is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.ToolSlots,
            Validate = (e, path, errors) =>
            {
                if (e.Amount?.Number is not { } n || n < 1 || n != Math.Floor(n)) errors.Add($"{path}: ToolSlots needs `amount`, how many Pokemon Tools the Pokemon may hold (a whole number of at least 1)");
                if (e.Binding is { } _b && _b != Binding.Instance) errors.Add($"{path}: ToolSlots is about the Pokemon that has the Ability; `binding` must be 'instance' or omitted");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "EvolvesAs", PauseDoc = new(63), Reads = new[] { "binding", "card" }, Produces = ResultKinds.None,
            // Read live by Modifiers.CanEvolveFrom when an evolution card is played from the hand; there is nothing to "run" (Eevee ex's Veevee 'volve).
            Execute = (_, e) => throw new InvalidOperationException("EvolvesAs is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.EvolvesAs,
            Validate = (e, path, errors) =>
            {
                if (string.IsNullOrWhiteSpace(e.Card)) errors.Add($"{path}: EvolvesAs needs `card`, the name of the Pokemon whose evolutions it takes (\"Eevee\")");
                if (e.Binding is { } _b && _b != Binding.Instance) errors.Add($"{path}: EvolvesAs is about the Pokemon that has the Ability; `binding` must be 'instance' or omitted");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "WeaknessMultiplier", PauseDoc = new(44), Reads = new[] { "amount", "binding" }, Produces = ResultKinds.None,
            // Read live when an attack is declared and its Weakness is applied; there is nothing to "run" (Bounded Field). A Stadium effect: its `condition` is about the ATTACKER.
            Execute = (_, e) => throw new InvalidOperationException("WeaknessMultiplier is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.WeaknessMultiplier,
            Validate = (e, path, errors) =>
            {
                if (e.Amount?.Number is not { } n || n < 2 || n != Math.Floor(n)) errors.Add($"{path}: WeaknessMultiplier needs a whole-number `amount` of at least 2 (2 for Bounded Field)");
                if (e.Binding is { } _b && _b != Binding.Global) errors.Add($"{path}: WeaknessMultiplier is a Stadium effect; `binding` must be 'global' or omitted");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "Reaction", PauseDoc = new(5, "which Pokémon (a `choose...` target)"), Reads = new[] { "anchor", "binding", "duration", "on", "target", "then" }, Produces = ResultKinds.Targets, IsReaction = true,
            Execute = StandingEffects.Reaction,
            MayPause = true,
            OwnsCondition = true,
            // Standing (passive ability / Tool): read when its event happens. Timed (inside an attack): a grant that needs a duration.
            PassiveChannel = _ => ModifierChannel.Reaction,
            RequiresDuration = true,
            Validate = ValidateReaction,
        };
        yield return new EffectPrimitive
        {
            Type = "EnergyMultiplier", PauseDoc = new(45), FilterIsPokemonChecks = true, Produces = ResultKinds.None,
            // Read live by EnergyAccounting whenever a cost is paid; there is nothing to "run".
            Execute = (_, e) => throw new InvalidOperationException("EnergyMultiplier is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.EnergyMultiplier,
            Validate = (e, path, errors) =>
            {
                if (e.Multiplier is null or < 1) errors.Add($"{path}: EnergyMultiplier needs a `multiplier` of at least 1");
                if (e.EnergyType is not { IsType: true }) errors.Add($"{path}: EnergyMultiplier needs the `energyType` it multiplies");
                if (e.Binding is { } _b && !Enum.IsDefined(_b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'");
            },
        };
        yield return Plain("ReduceDamage", InterceptEffects.ReduceDamage, InterceptEffects.ValidateReduceDamage, produces: ResultKinds.None, answersEvents: InterceptEffects.ReduceDamageEvents,
            reads: new[] { "amount" },
            pauseDoc: new(59));
        yield return Plain("SurviveKnockout", InterceptEffects.SurviveKnockout, InterceptEffects.ValidateSurviveKnockout, produces: ResultKinds.None, answersEvents: InterceptEffects.SurviveKnockoutEvents,
            reads: new[] { "amount" },
            pauseDoc: new(60));
        yield return Plain("KnockoutDestination", InterceptEffects.KnockoutDestination, InterceptEffects.ValidateKnockoutDestination, produces: ResultKinds.None, answersEvents: InterceptEffects.KnockoutDestinationEvents,
            reads: new[] { "destination" },
            pauseDoc: new(37));
        yield return Plain("KnockoutPoints", InterceptEffects.KnockoutPoints, InterceptEffects.ValidateKnockoutPoints, produces: ResultKinds.None, answersEvents: InterceptEffects.KnockoutPointsEvents,
            reads: new[] { "amount" },
            pauseDoc: new(61));
        yield return Plain("Switch", FlowEffects.Switch, (e, path, errors) =>
        {
            // `target` names whose Active is switched out; the replacement comes from THAT player's Bench. A `destination` query that reads the other player's Bench loaded fine and ended in an
            // EngineFault when the card was played ("the target is not on the Bench"): found by the Milestone 3 probes (register U24).
            if (e.Destination?.Spec is QueryTarget { Query.Owner: "self" or "opponent" } replacement)
            {
                var side = EffectTargets.SideOf(e.Target, "self");
                if (replacement.Query.Owner != side)
                    errors.Add($"{path}.destination: the replacement comes from the Bench of the player whose Active is switched ({side}), but this query reads the {replacement.Query.Owner}'s Bench: set its `owner` to \"{side}\"");
            }
        }, mayPause: true, asks: _ => true, produces: ResultKinds.Targets,
            reads: new[] { "target", "destination", "chooser" },
            pauseDoc: new(18, "which Benched Pokémon replaces the Active (the controller or, e.g. Sabrina, the opponent)"));
        // A reveal is settled before any damage is dealt: Honey Rush shows its Sweet Honey first, even when its damage then knocks the Defending Pokemon out.
        yield return new() { Type = "RevealHand", PauseDoc = new(56), Reads = new[] { "target", "filter", "public", "count" }, Execute = InformationEffects.RevealHand, Produces = ResultKinds.None, PhaseOf = _ => AttackPhase.PreDamage, Validate = (e, path, errors) =>
        {
            errors.AddRange(FilterVocabulary.Problems(e.Filter, path));
            if (e.Count is < 1) errors.Add($"{path}: RevealHand `count` is how many random cards are looked at, at least 1 (leave it out for the whole hand)");
        } };
        yield return new() { Type = "RevealDeck", PauseDoc = new(40), Reads = new[] { "target", "count", "filter", "public", "remainder" }, Execute = InformationEffects.RevealDeck, Produces = ResultKinds.Targets | ResultKinds.Count, PhaseOf = _ => AttackPhase.PreDamage, Validate = (e, path, errors) =>
        {
            errors.AddRange(FilterVocabulary.Problems(e.Filter, path));
            if (e.Public != true) errors.Add($"{path}: RevealDeck is always shown to both players: write \"public\": true");
            if (e.Count is < 1) errors.Add($"{path}: RevealDeck `count` (the top cards to reveal) is at least 1; leave it out for the whole deck");
            if (e.Remainder is not (null or DeckRemainder.Shuffle)) errors.Add($"{path}: RevealDeck's `remainder` can only be \"shuffle\" (the deck is shuffled once the cards were shown); left out, they stay where they are");
        } };
        yield return Plain("LookAtDeck", InformationEffects.LookAtDeck, ValidateLookAtDeck, mayPause: true, asks: e => e.Take != null, produces: ResultKinds.None,
            reads: new[] { "target", "count", "take", "destination", "remainder", "filter" },
            pauseDoc: new(23, "which of the cards looked at go into the hand (a legacy `instance` choice, shown to the chooser only)", "with `take`"));
        yield return Plain("ShuffleHandIntoDeck", InformationEffects.ShuffleHandIntoDeck, produces: ResultKinds.Count,
            reads: new[] { "target" },
            pauseDoc: new(57));
        yield return Plain("ShuffleDeck", InformationEffects.ShuffleDeck, produces: ResultKinds.Count,
            reads: new[] { "target" },
            pauseDoc: new(58));
        yield return Plain("KnockOut", PokemonEffects.KnockOut, mayPause: true, produces: ResultKinds.Targets,
            reads: new[] { "target" },
            pauseDoc: new(28, "which Pokémon is Knocked Out (a `choose...` target)"));
        yield return Plain("SetRemainingHp", PokemonEffects.SetRemainingHp, (e, path, errors) =>
        {
            if (e.Amount == null || (e.Amount.Number == null && !e.Amount.IsComputed)) errors.Add($"{path}: SetRemainingHp needs an `amount`: the HP the Pokemon is left with (10), or a measure ({{\"subject\": \"activeOpponent\", \"count\": \"halfRemainingHp\"}})");
            else if (e.Amount.Number is { } hp && (hp < 0 || hp % 10 != 0)) errors.Add($"{path}: SetRemainingHp `amount` is 0 or a multiple of 10");
        }, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "target", "amount" },
            pauseDoc: new(29, "which Pokémon's remaining HP is set (a `choose...` target)"));
        yield return new EffectPrimitive
        {
            Type = "RepeatAttack", PauseDoc = new(64), Reads = new[] { "amount" }, Produces = ResultKinds.None, Execute = AttackEffects.RepeatAttack, RepeatsAttack = true,
            Validate = (e, path, errors) =>
            {
                if (e.Amount?.Number is not { } n || n < 1 || n != Math.Floor(n)) errors.Add($"{path}: RepeatAttack needs `amount`, the damage of the second attack (a whole number, 1 or more)");
                if (e.Condition != null) errors.Add($"{path}: RepeatAttack must be unconditional");
            },
        };
        yield return Plain("ReturnPokemon", PokemonEffects.ReturnPokemon, (e, path, errors) =>
        {
            if (e.Destination is not { IsRef: false, Spec: null, Keyword: "hand" or "deck" }) errors.Add($"{path}: ReturnPokemon needs `destination` 'hand' or 'deck'");
        }, mayPause: true, produces: ResultKinds.Targets, canResolve: PokemonEffects.ReturnPokemonCanResolve,
            reads: new[] { "target", "destination" },
            pauseDoc: new(27, "which Pokémon returns to the hand or deck (a `choose...` target)"));
        yield return new EffectPrimitive
        {
            Type = "EvolveFromDeck", PauseDoc = new(20, "which Pokémon evolves (a `choose...` target); the evolution card itself is picked at random"), Reads = new[] { "target", "filter" }, Produces = ResultKinds.Targets | ResultKinds.Count, Execute = PokemonEffects.EvolveFromDeck, MayPause = true,
            AsksPlayer = e => PauseAnalysis.Chooses(e.Target), CanResolve = PokemonEffects.EvolveFromDeckCanResolve,
            Validate = (e, path, errors) =>
            {
                if (EffectTargets.SideOf(e.Target, "self") == "opponent") errors.Add($"{path}: EvolveFromDeck evolves one of your own Pokemon; `target` cannot be on the opponent's side");
                errors.AddRange(FilterVocabulary.Problems(e.Filter, path, new[] { "type", "name", "stage" }));
            },
        };
        yield return new EffectPrimitive
        {
            Type = "EvolveFromHand", PauseDoc = new(21, "which Pokémon evolves (a `choose...` target), then which card from the hand when different cards fit it"), Reads = new[] { "target", "skipStage" }, Produces = ResultKinds.Targets | ResultKinds.Count, Execute = PokemonEffects.EvolveFromHand, MayPause = true,
            AsksPlayer = _ => true, CanResolve = PokemonEffects.EvolveFromHandCanResolve, // which card, when different cards in the hand fit the Pokemon, is asked whatever the target
            Validate = (e, path, errors) =>
            {
                if (EffectTargets.SideOf(e.Target, "self") == "opponent") errors.Add($"{path}: EvolveFromHand evolves one of your own Pokemon; `target` cannot be on the opponent's side");
                if (e.Filter != null) errors.Add($"{path}: EvolveFromHand has no `filter`: put the conditions on the Pokemon in the `target` query (the `evolutionInHand` check)");
            },
        };
        yield return Plain("Devolve", PokemonEffects.Devolve, mayPause: true, produces: ResultKinds.Targets,
            reads: new[] { "target" },
            pauseDoc: new(30, "which Pokémon devolves (a `choose...` target)"));
        yield return new EffectPrimitive
        {
            Type = "CopyAttack", PauseDoc = new(31, "which attack to use as this attack (`copyFrom: \"opponentHandAndDeck\"` picks at random and asks nobody)"), Reads = new[] { "copyFrom", "onUnpayable", "requireCost" }, Produces = ResultKinds.None, Execute = AttackEffects.CopyAttack, MayPause = true, Copies = CopyKind.Attack,
            // Choosing among the attacks on offer is a decision; only "opponentHandAndDeck" picks at random and asks nobody.
            AsksPlayer = e => e.CopyFrom != CopySource.OpponentHandAndDeck,
            // Which attack is used decides everything about the attack (its damage included), so it is settled before any damage is computed.
            PhaseOf = _ => AttackPhase.PreDamage,
            Validate = (e, path, errors) =>
            {
                if (e.Target != null) errors.Add($"{path}: CopyAttack has no `target` - `copyFrom` says whose attacks it copies");
                if (e.CopyFrom == CopySource.OpponentHandAndDeck && e.OnUnpayable != null) errors.Add($"{path}: `onUnpayable` is for choosing an attack; 'opponentHandAndDeck' picks at random, then uses it if it can be paid (or whatever `requireCost` says)");
                if (e.OnUnpayable != null && e.RequireCost != null) errors.Add($"{path}: CopyAttack `onUnpayable` and `requireCost` both decide what an unpayable attack does: use one");
            },
        };
        yield return new EffectPrimitive
        {
            Type = "PreviousEvolutionAttacks", PauseDoc = new(55), Produces = ResultKinds.None,
            // Read live by Legality.UsableAttacks whenever the attacks a Pokemon may declare are listed; there is nothing to "run".
            Execute = (_, e) => throw new InvalidOperationException("PreviousEvolutionAttacks is passive-only and is never executed"),
            PassiveOnly = true,
            PassiveChannel = _ => ModifierChannel.AttackGrant,
            Validate = (e, path, errors) => { if (e.Binding is { } b && !Enum.IsDefined(b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'"); },
        };
        yield return Plain("MoveDamage", PokemonEffects.MoveDamage, (e, path, errors) =>
        {
            if (e.Target == null) errors.Add($"{path}: MoveDamage needs a `target` (the Pokemon the damage comes from)");
            if (e.Amount != null && e.Amount.Number is not > 0) errors.Add($"{path}: MoveDamage `amount` is a positive number (how much of the damage moves); leave it out to move all of it");
            // Chosen whether written as a canonical object or as a keyword such as "chooseOwn".
            if (PauseAnalysis.Chooses(e.Destination)) errors.Add($"{path}.destination: the Pokemon that receives the damage is fixed ('self' or a ref), not chosen - a second choice in one effect cannot be resumed");
        }, mayPause: true, produces: ResultKinds.Targets | ResultKinds.Count,
            reads: new[] { "target", "destination", "amount" },
            pauseDoc: new(33, "which Pokémon the damage comes from; the receiving Pokémon is fixed (a chosen one is rejected at load)"));
        yield return new EffectPrimitive
        {
            Type = "PutOnBench", PauseDoc = new(34, "which card (a `card` query, e.g. over a discard pile) goes onto the Bench"), Reads = new[] { "target" }, Produces = ResultKinds.Targets | ResultKinds.Count, Execute = CardEffects.PutOnBench, MayPause = true, CanResolve = PokemonEffects.PutOnBenchCanResolve,
            Validate = (e, path, errors) => { if (e.Target?.Spec is not QueryTarget { Query.Entity: "card" }) errors.Add($"{path}: PutOnBench needs a canonical `target`: a `card` query (e.g. over a discard pile)"); },
        };
        yield return Plain("ArrangeDeckTop", CardEffects.ArrangeDeckTop, (e, path, errors) =>
        {
            if (e.Count != null && e.Per != null) errors.Add($"{path}: ArrangeDeckTop takes a `count` (a number) or a `per` (a measure), not both");
            if (e.Count is < 1) errors.Add($"{path}: ArrangeDeckTop `count` is at least 1");
            // Whose deck: a player keyword. A Pokemon query would name no deck.
            if (e.Target != null && e.Target.Keyword is not ("self" or "allOpponent"))
                errors.Add($"{path}: ArrangeDeckTop `target` is a player keyword: 'self' (default) or 'allOpponent' - whose deck is looked at");
        }, mayPause: true, asks: _ => true, produces: ResultKinds.Count,
            reads: new[] { "count", "per", "target" },
            pauseDoc: new(22, "the order of the top cards of the deck looked at, your own or your opponent's (legacy `order` choice, shown to the chooser only)"));

        yield return new EffectPrimitive
        {
            Type = "DamageModifier", PauseDoc = new(6, "which Pokémon (a `choose...` target)", "instance-bound"), Reads = new[] { "amount", "appliesToBench", "appliesWhen", "attackId", "binding", "direction", "duration", "nonStackingGroup", "target" }, Produces = ResultKinds.Targets,
            CarriesAppliesWhen = e => e.Duration is not (null or Duration.Instant),
            Execute = StandingEffects.DamageModifier,
            MayPause = true,
            OwnsCondition = true,
            // An `instant` modifier inside an attack is part of THAT attack's damage total (Blastoise); a timed one is a tag for later attacks.
            PhaseOf = e => e.Duration == Duration.Instant ? AttackPhase.DamageBonus : AttackPhase.Immediate,
            DamageBonus = (ctx, e, cost) => StandingEffects.ComputeInstantDamageModifierBonus(ctx, e, cost),
            PassiveChannel = e => e.Direction == Direction.Incoming ? ModifierChannel.IncomingDamage : ModifierChannel.OutgoingDamage,
            Validate = (e, path, errors) =>
            {
                if (e.Direction is { } _d && !Enum.IsDefined(_d)) errors.Add($"{path}: unknown direction '{e.Direction?.Camel()}' (expected 'incoming' or 'outgoing')");
                if (e.Binding is { } _b && !Enum.IsDefined(_b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}' (expected 'instance', 'team' or 'global')");
                if (!Durations.IsKnownForDamageModifier(e)) errors.Add($"{path}: unknown duration '{e.Duration?.Camel()}'" + (e.Duration == Duration.UntilLeavesActive ? " for a modifier that is not on one Pokemon (`binding: \"instance\"`)" : ""));
                if (e.AttackId != null && e.Direction == Direction.Incoming) errors.Add($"{path}: `attackId` only restricts OUTGOING damage (it names the attack of the Pokemon that carries the modifier)");
            },
        };

        yield return new EffectPrimitive
        {
            Type = "DamagePrevention", PauseDoc = new(8, "which Pokémon (a `choose...` target)", "incoming"), Reads = new[] { "binding", "direction", "duration", "includesAbilityDamage", "target" }, Produces = ResultKinds.Targets,
            Execute = StandingEffects.DamagePrevention,
            MayPause = true,
            // "Outgoing" voids the attack's own damage and must be known before any damage is computed (Moltres).
            PhaseOf = e => e.Direction == Direction.Outgoing ? AttackPhase.PreDamage : AttackPhase.Immediate,
            PassiveChannel = e => e.Direction is null or Direction.Incoming ? ModifierChannel.DamageImmunity : null,
            Validate = (e, path, errors) =>
            {
                ValidatePrevention(e, path, errors, allowOutgoing: true);
                if (e.IncludesAbilityDamage == true && (e.Direction == Direction.Outgoing || e.Duration != Duration.Permanent))
                    errors.Add($"{path}: `includesAbilityDamage` belongs on an incoming, permanent prevention (a Tool or passive Ability that prevents damage while it is in play)");
                // `binding` says whose Pokemon a STANDING prevention reaches: a Stadium's must be "global" ("Benched Pokemon, both yours and your opponent's", Sunken Temple). An attack's or Trainer's
                // prevention lands on its `target` and would ignore it, so there it is refused rather than silently dropped.
                if (e.Binding != null && e.Duration != Duration.Permanent)
                    errors.Add($"{path}: `binding` belongs on a permanent prevention (a Stadium, Tool or passive Ability); this one lands on its `target`");
            },
        };

        yield return new EffectPrimitive
        {
            Type = "EffectPrevention", PauseDoc = new(9, "which Pokémon (a `choose...` target)"), Reads = new[] { "direction", "duration", "target" }, Produces = ResultKinds.Targets,
            Execute = StandingEffects.EffectPrevention,
            MayPause = true,
            PassiveChannel = e => e.Direction is null or Direction.Incoming ? ModifierChannel.EffectImmunity : null,
            Validate = (e, path, errors) => ValidatePrevention(e, path, errors, allowOutgoing: false),
        };

        yield return new EffectPrimitive
        {
            Type = "VariableDamage", PauseDoc = new(41), Reads = new[] { "amount", "amounts", "per", "target", "direction" }, Produces = ResultKinds.Targets,
            Execute = DamageEffects.VariableDamage,
            Validate = (e, path, errors) =>
            {
                if (e.Amounts == null) return;
                if (e.Per == null) errors.Add($"{path}: `amounts` is a table indexed by the count `per` gives, so it needs a `per`");
                if (e.Amount != null) errors.Add($"{path}: give `amount` (a rate, multiplied by the count) or `amounts` (a table indexed by the count), not both");
                if (e.Amounts.Count == 0) errors.Add($"{path}: `amounts` is empty; list the bonus for a count of 0, 1, 2, ...");
                if (e.Amounts.Any(a => a < 0)) errors.Add($"{path}: `amounts` holds a negative number; a bonus can't be negative");
            },
            PhaseOf = _ => AttackPhase.DamageBonus,
            DamageBonus = (ctx, e, _) => DamageEffects.ComputeVariableDamageBonus(ctx, e),
        };

        yield return new EffectPrimitive
        {
            Type = "FlipCoins", PauseDoc = new(13, "which Pokémon to pin - asked before the first coin"), Reads = new[] { "coins", "mode", "onHeads", "onTails", "perHeads", "target" }, Produces = ResultKinds.Targets | ResultKinds.Count | ResultKinds.Verdict,
            Execute = FlowEffects.FlipCoins,
            MayPause = true,
            Validate = (e, path, errors) =>
            {
                // Left out, `coins` quietly meant one coin. How many coins a flip makes is part of what the card says, so it is written down: a number, a reference to an
                // earlier result, or "untilTails".
                if (e.Coins == null) errors.Add($"{path}: FlipCoins needs `coins`: a number, a reference to an earlier result, or \"untilTails\"");
                else if (e.Coins.Keyword != null && !e.Coins.IsKeyword("untilTails")) errors.Add($"{path}.coins: unknown keyword '{e.Coins.Keyword}' (the only one is \"untilTails\")");
                else if (e.Coins.Number is { } written && written > EffectToolkit.MaxCoinFlips) errors.Add($"{path}.coins: at most {EffectToolkit.MaxCoinFlips} coins can be flipped at once (got {written})");
            },
            // A container's phase is that of what it contains: a coin flip that can void the attack must resolve before damage does.
            PhaseOf = e => reg.Effects.AnyNested(AttackPhase.PreDamage, e.PerHeads, e.OnHeads, e.OnTails) ? AttackPhase.PreDamage : AttackPhase.Immediate,
        };

        yield return new EffectPrimitive
        {
            Type = "Denial", PauseDoc = new(7, "which Pokémon (a `choose...` target)", "Pokémon-bound"), Reads = new[] { "appliesWhen", "attackId", "binding", "deny", "duration", "gate", "pick", "scope", "statuses", "target" }, Produces = ResultKinds.Targets,
            Execute = StandingEffects.Denial,
            MayPause = true,
            PassiveChannel = _ => ModifierChannel.Denial,
            PassiveTargetError = PassiveDenialTargetError(reg),
            RequiresDuration = true,
            Validate = ValidateDenial(reg),
        };

        var costModifier = new EffectPrimitive
        {
            Type = "CostModifier", PauseDoc = new(10, "which Pokémon (a `choose...` target)"), Reads = new[] { "amount", "appliesWhen", "attackId", "binding", "costType", "duration", "energyType", "target" }, Produces = ResultKinds.Targets,
            CarriesAppliesWhen = e => e.CostType == CostKind.Attack && e.Duration is not (null or Duration.Instant),
            Execute = StandingEffects.CostModifier,
            MayPause = true,
            // Passive: "this Pokemon has no Retreat Cost" (Giratina, Wimpod, Heatran) = amount "all". Only the retreat cost has a standing form.
            PassiveChannel = e => e.CostType == CostKind.Attack ? ModifierChannel.AttackCost : ModifierChannel.RetreatCost,
            // The desugarer writes CostModifier's default target (activeSelf) explicitly; for a standing effect it still means "the holder".
            PassiveTargetError = e => e.Target == null || e.Target.Keyword is "self" or "activeSelf" || e.Target.Spec is SelfTarget
                ? null : "a passive cost modifier acts on its own Pokemon, so `target` must be omitted or 'self'",
            Validate = (e, path, errors) =>
            {
                if (!Durations.IsKnown(e.Duration)) errors.Add($"{path}: unknown duration '{e.Duration?.Camel()}'");
                if (e.Amount?.Number == null && !(e.Amount?.IsKeyword("all") ?? false)) errors.Add($"{path}: CostModifier needs a numeric `amount` (negative lowers the cost) or \"all\" (no cost at all)");
                if (e.CostType == CostKind.Attack)
                {
                    // "cost 1 less [G]" / "cost 1 [C] more": the Energy type it changes. A keyword (all / any / random) names no type, so the change would never apply.
                    if (e.EnergyType is { } et && et.TypeName == null) errors.Add($"{path}: an attack-cost CostModifier names one Energy type in `energyType` (or none, for colorless), not '{et}'");
                }
                else
                {
                    if (e.EnergyType != null) errors.Add($"{path}: `energyType` only goes with `costType: \"attack\"` (a retreat cost is a number of Energy, whatever the types)");
                    if (e.AttackId != null) errors.Add($"{path}: `attackId` only goes with `costType: \"attack\"`");
                }
                if (e.Binding is { } _b && !Enum.IsDefined(_b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'");
            },
        };
        yield return costModifier;
        yield return Plain("RetreatCost", StandingEffects.CostModifier, mayPause: true, produces: ResultKinds.Targets,
            reads: new[] { "amount", "appliesWhen", "attackId", "binding", "costType", "duration", "energyType", "target" },
            pauseDoc: new(11, "which Pokémon (a `choose...` target)")); // deprecated alias from an earlier card batch
    }

    /// <summary>MoveEnergy: some Energy type must be named, `source` / `destination` must be selectors the engine knows, and `destination` is required.</summary>
    private static void ValidateMoveEnergy(EffectData e, string path, List<string> errors)
    {
        if (e.Target != null && (e.Target.Spec is not QueryTarget { Query.Entity: "pokemon", Selection.Cardinality: ExactlyCardinality { Value: 1, Per: null } }
            || e.Amount?.IsKeyword("all") != true || e.Distribution != null || e.Destination?.Keyword is not ("self" or "activeSelf" or "activeOpponent")))
            errors.Add($"{path}: MoveEnergy's `target` selects one source Pokemon and requires `amount: \"all\"`, no distribution, and a fixed destination keyword");
        if (e.EnergyType == null && e.EnergyTypes is not { Count: > 0 }) errors.Add($"{path}: MoveEnergy needs `energyType` (or `energyTypes`); use \"all\" for any type");
        if (e.Destination == null) errors.Add($"{path}: MoveEnergy needs a `destination` (the Pokemon that receives the Energy)");
        else if (e.Destination.Keyword != null && !TargetSpecs.TryFromKeyword(e.Destination.Keyword, out _))
            errors.Add($"{path}.destination: unknown target keyword '{e.Destination.Keyword}'");
        if (e.Distribution != null)
        {
            if (e.Distribution != Distribution.PlayerChoice) errors.Add($"{path}: MoveEnergy's only `distribution` is \"playerChoice\" (the controller divides the Energy among the destination Pokemon)");
            if (e.EnergyType is not ({ IsType: true } or { IsAll: true }) || e.EnergyTypes != null) errors.Add($"{path}: a MoveEnergy with a `distribution` names one Energy type, or \"all\" for every type (each type is divided separately)");
            if (e.EnergyType is { IsAll: true } && e.Id != null) errors.Add($"{path}: a MoveEnergy that moves \"all\" Energy in any way is stored as one effect per Energy type, so it cannot have an `id`; write the type you want to refer to");
            if (e.Pool != null && !(e.Pool.IsKeyword("all") || e.Pool.Number is >= 1)) errors.Add($"{path}: `pool` is \"all\" or a number of 1 or more");
            if (e.PerRecipient is < 1) errors.Add($"{path}: `perRecipient` is 1 or more");
            if (e.Destination == null || e.Destination.Keyword == null || !TargetSpecs.TryFromKeyword(e.Destination.Keyword, out var dspec) || dspec is not QueryTarget) errors.Add($"{path}: a MoveEnergy with a `distribution` needs a `destination` keyword that selects several Pokemon (e.g. \"benchSelf\")");
        }
        else if (e.Pool != null) errors.Add($"{path}: `pool` only goes with a `distribution` on MoveEnergy");
        else if (e.PerRecipient != null) errors.Add($"{path}: `perRecipient` only goes with a `distribution` on MoveEnergy");
        if (e.Source == null) errors.Add($"{path}: MoveEnergy needs a `source` selector (e.g. \"benchSelf\", \"self\")");
        else if (!KeywordOrRef.IsRef(e.Source) && !TargetSpecs.TryFromKeyword(e.Source, out _)) errors.Add($"{path}.source: unknown selector '{e.Source}'");
    }

    private static void ValidateReaction(EffectData e, string path, List<string> errors)
    {
        if (e.On is not { } on || !Enum.IsDefined(on)) errors.Add($"{path}: Reaction needs `on` - one of {string.Join(", ", ReactionEvents.Names)}");
        if (e.Then is not { Count: > 0 }) errors.Add($"{path}: Reaction needs a non-empty `then` list of effects to run");
        if (!Durations.IsKnown(e.Duration)) errors.Add($"{path}: unknown duration '{e.Duration?.Camel()}'");
        if (e.Duration == Duration.Instant) errors.Add($"{path}: 'instant' has no meaning for a Reaction; omit `duration` for a standing one or use 'opponentNextTurn', 'yourNextTurn', 'thisTurn' or 'permanent'");
        if (e.Binding is { } _b && !Enum.IsDefined(_b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'");
        if (e.Anchor is { } anchor && !Enum.IsDefined(anchor)) errors.Add($"{path}: unknown anchor '{anchor.Camel()}' (expected 'pokemon' or 'spot')");
        if (e.Anchor == ReactionAnchor.Spot)
        {
            // A spot reaction is left by an effect for a while (an attack, a Trainer); it hears the events announced to the whole board, and it belongs to one spot.
            if (e.Duration is null or Duration.Permanent or Duration.UntilLeavesActive)
                errors.Add($"{path}: a Reaction with `anchor: \"spot\"` is left for a while by an attack or a Trainer: give it a `duration` of 'thisTurn', 'opponentNextTurn' or 'yourNextTurn'");
            if (e.On is { } spotOn && !Reactions.SpotEvents.Contains(spotOn.Camel()))
                errors.Add($"{path}: a Reaction with `anchor: \"spot\"` can only answer {string.Join(", ", Reactions.SpotEvents)} (events announced to the whole board), not '{spotOn.Camel()}'");
            if (e.Binding is { } spotBinding && spotBinding != Binding.Instance)
                errors.Add($"{path}: a Reaction with `anchor: \"spot\"` belongs to one spot; `binding` must be omitted");
            if (EffectTargets.TryFor(e.Target, "self") is QueryTarget { Selection.Cardinality: AllCardinality })
                errors.Add($"{path}: a Reaction with `anchor: \"spot\"` marks ONE spot: its `target` picks one Pokemon");
        }
    }

    private static Action<EffectData, string, List<string>> ValidateDenial(Registries reg) => (e, path, errors) =>
    {
        if (string.IsNullOrEmpty(e.Deny)) { errors.Add($"{path}: Denial needs `deny` (one of: {string.Join(", ", reg.Denials.Names)})"); return; }
        if (!reg.Denials.TryGet(e.Deny, out var kind))
        {
            errors.Add($"{path}: unknown denial kind '{e.Deny}' (known: {string.Join(", ", reg.Denials.Names)})");
            return;
        }
        if (!Durations.IsKnownForDenial(e.Duration)) errors.Add($"{path}: unknown duration '{e.Duration?.Camel()}'");
        if (e.Duration == Duration.Instant) errors.Add($"{path}: 'instant' has no meaning for a denial; use 'thisTurn', 'opponentNextTurn', 'yourNextTurn', 'untilLeavesActive' or 'permanent'");
        if (e.Duration == Duration.UntilLeavesActive && kind.Subject != DenialSubject.Pokemon)
            errors.Add($"{path}: 'untilLeavesActive' only makes sense for a Pokemon-bound denial; '{kind.Name}' binds a player");
        if (e.AttackId != null && e.Deny != DenialKinds.Attack) errors.Add($"{path}: `attackId` only applies to an `attack` denial (\"this Pokemon can't use Big Beat\")");
        if (e.Statuses != null && e.Deny != DenialKinds.SpecialCondition) errors.Add($"{path}: `statuses` only applies to a `specialCondition` denial (\"can't be Asleep\")");
        if (e.Pick is not (null or "random")) errors.Add($"{path}: Denial `pick` can only be \"random\" (got '{e.Pick}')");
        else if (e.Pick == "random" && (e.Deny != DenialKinds.Attack || e.AttackId != null)) errors.Add($"{path}: `pick: \"random\"` chooses which of the target's attacks is denied, so it needs `deny: \"attack\"` and no `attackId`");
        if (e.Gate is { } _g && !Enum.IsDefined(_g)) errors.Add($"{path}: unknown gate '{e.Gate?.Camel()}' (only 'coinFlip' exists)");
        if (e.Gate != null && !kind.AllowsCoinGate) errors.Add($"{path}: '{kind.Name}' cannot be gated by a coin flip (the engine only flips at the moment of an attack)");
        if (e.AppliesWhen != null && e.Deny != DenialKinds.SpecialCondition) errors.Add($"{path}: `appliesWhen` only goes with a `specialCondition` denial (\"each of your Pokemon that has any Energy attached\"); use `scope` for the others");
        if (e.Scope?.Position is not (null or "active" or "bench")) errors.Add($"{path}: unknown scope position '{e.Scope?.Position}' (expected 'active' or 'bench')");
        if (e.Binding is { } _b && !Enum.IsDefined(_b)) errors.Add($"{path}: unknown binding '{e.Binding?.Camel()}'");
    };

    /// <summary>A passive denial's `target`: omitted/"self" for a Pokemon-bound kind; for a player-bound kind, the side it binds ("allOpponent" for Aerodactyl).</summary>
    private static Func<EffectData, string?> PassiveDenialTargetError(Registries reg) => e =>
    {
        if (!reg.Denials.TryGet(e.Deny ?? "", out var kind)) return null; // reported by ValidateDenial
        bool selfOnly = e.Target == null || e.Target.Keyword == "self" || e.Target.Spec is SelfTarget;
        if (kind.Subject == DenialSubject.Pokemon)
            return selfOnly ? null : $"a passive '{kind.Name}' denial binds its own Pokemon (reach it further with `binding` and `scope`), so `target` must be omitted or 'self'";
        if (e.Target == null) return $"'{kind.Name}' binds a player: say which with `target` ('allOpponent' for your opponent, 'self' for you)";
        return EffectTargets.TryFor(e.Target, "self") is QueryTarget { Selection.SelectionMode: null } || selfOnly
            ? null
            : "a player-bound denial names a side with a fixed keyword such as 'allOpponent'; it cannot ask anyone to choose";
    };

    /// <summary>Shared by DamagePrevention and EffectPrevention: `instant` means nothing for a prevention, and the old default silently turned it into "this turn".</summary>
    private static void ValidatePrevention(EffectData e, string path, List<string> errors, bool allowOutgoing)
    {
        bool ok = e.Direction is null or Direction.Incoming || (allowOutgoing && e.Direction == Direction.Outgoing);
        if (!ok) errors.Add($"{path}: unknown direction '{e.Direction?.Camel()}' (expected {(allowOutgoing ? "'incoming' or 'outgoing'" : "'incoming'")}); durations like 'opponentNextTurn' belong in `duration`");
        if (!Durations.IsKnown(e.Duration)) errors.Add($"{path}: unknown duration '{e.Duration?.Camel()}'");
        if (e.Direction != Direction.Outgoing && e.Duration == Duration.Instant)
            errors.Add($"{path}: 'instant' has no meaning for a prevention (it would silently become 'thisTurn'); use 'thisTurn', 'opponentNextTurn' or 'permanent'");
    }
}
