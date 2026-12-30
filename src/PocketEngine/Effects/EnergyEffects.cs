using PocketEngine.Engine;
using PocketEngine.Events;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Effects.EffectToolkit;
using static PocketEngine.Effects.ConditionEvaluator;
using static PocketEngine.Effects.EffectRunner;
using static PocketEngine.Effects.DamageEffects;
using static PocketEngine.Effects.EnergyEffects;
using static PocketEngine.Effects.CardEffects;
using static PocketEngine.Effects.StandingEffects;
using static PocketEngine.Effects.FlowEffects;

namespace PocketEngine.Effects;

/// <summary>Primitives that attach, discard or move Energy.</summary>
internal static class EnergyEffects
{

    /// <summary>
    /// Attaches Energy to a Pokemon from a `source`:
    ///   "energyZone"  - generative: the named `energyType` appears (Electabuzz, Misty); the once-a-turn attach action is separate.
    ///   "discardPile" - recovery: the Energy comes out of YOUR Energy Discard Pile (Volkner, Flame Patch). `amount` (default 1) is a ceiling - a pile
    ///                   holding fewer attaches what there is. `energyType` / `energyTypes` say which types qualify; "any" (or none) lets you pick
    ///                   among whatever the pile holds, which is a real choice only when the pile holds more than one qualifying type.
    /// The recipient is resolved first, by the shared targeting pipeline, so a Pokemon that EffectPrevention shields is never touched and the pile is
    /// not spent on it. Returns the recipient with the number of Energy attached as its Count.
    /// </summary>
    public static EffectResult AttachEnergy(ResolutionContext ctx, EffectData effect)
    {
        if (effect.DifferentTypes == true) return AttachDifferentTypes(ctx, effect);
        if (effect.Distribution != null) return AttachEnergyDistributed(ctx, effect);
        bool fromPile = effect.Source == "discardPile"; // the only form with a second decision, so the only one that must hold its report back
        var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id, deferAnnounce: fromPile);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var instance = resolution.Instance;
        if (instance == null) { resolution.Announce?.Invoke(); return EffectResult.None; }
        if (fromPile) return AttachFromEnergyDiscard(ctx, effect, resolution, instance);
        var energyType = EnergyTypeToAttach(ctx, effect);
        // `energyType: "random"` from the Energy Zone ("a random Energy from among [G] [R] [W] [L] [P] [F] [D] [M]", Sableye's Jeweled Gift): the engine draws one of the eight Energy types
        // (seeded, replay-stable), once per attach: with `amount` 2 each Energy is its own draw. Dragon and Colorless are not Energy a card can produce, so they are not in the draw.
        bool randomType = effect.EnergyType is { IsRandom: true };
        if (energyType == null && !randomType) return EffectResult.None;
        if (EnergyZoneAttachDenied(ctx, effect, instance)) return EffectResult.None;
        // `amount` (default 1) is how many are attached: "Take 2 [F] Energy from your Energy Zone and attach it to this Pokemon" (Pupitar, Rika). Each one is its own attachment (its own event, and a
        // "whenever you attach" reaction such as Flame Aura's sees each).
        int amount = Math.Max(1, IntOf(ctx, effect.Amount, 1));
        for (int i = 0; i < amount; i++)
        {
            var type = randomType ? EnergyTypes.Producible[ctx.Rng.IntRange(EnergyTypes.Producible.Count)] : energyType!;
            instance.AttachedEnergy.Add(type);
            ctx.Events.Emit(new EnergyAttached(PlayerId: resolution.Owner.PlayerId, InstanceId: instance.InstanceId, EnergyType: type, Source: effect.Source ?? "effect"));
            if (effect.Source == "energyZone") ctx.Engine.EnergyAttachedFromZone(ctx.State.Player(instance.OwnerId), instance, type);
        }
        return EffectResult.ForTarget(instance.InstanceId, amount);
    }

    /// <summary>
    /// The Energy type an attach-from-nowhere makes: the one the card names, or - for a keyword such as "any" - the one the player answered with. An answer is only taken if it
    /// IS an Energy type: a scripted or hand-made answer of "banana" must not put an Energy of that type on a Pokemon.
    /// </summary>
    private static string? EnergyTypeToAttach(ResolutionContext ctx, EffectData effect) =>
        effect.EnergyType?.TypeName ?? (EnergyTypes.IsKnown(ctx.Choice.EnergyType) ? ctx.Choice.EnergyType : null);

    private static EffectResult AttachFromEnergyDiscard(ResolutionContext ctx, EffectData effect, TargetResolution recipient, CardInstance instance)
    {
        var pile = ctx.State.Player(ctx.ActingPlayerId).EnergyDiscard;
        var filters = EnergyFilters(effect);
        var query = new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { Zones.EnergyDiscard }), Owner = "self", Filters = filters };
        // `energyType: "random"` ("attach 2 random Energy from your discard pile", Lusamine): the engine draws them (seeded, replay-stable), so only the Pokemon is a decision.
        var spec = new QueryTarget(query, effect.EnergyType is { IsRandom: true }
            ? new SelectionSpec { Cardinality = new ExactlyCardinality(Math.Max(0, IntOf(ctx, effect.Amount, 1))), SelectionMode = SelectionModes.Random }
            : new SelectionSpec
            {
                Cardinality = new ExactlyCardinality(Math.Max(0, IntOf(ctx, effect.Amount, 1))),
                SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller, Prompt = "Choose Energy from your Energy Discard Pile", PromptMessage = ChoicePrompt.Of("prompt.energy.discard-pile"),
            });
        var env = EnvOf(ctx);
        var candidates = TargetSelector.Evaluate(query, env);
        if (!SelectSecondStage(ctx, spec, candidates, env, recipient.Stage, "AttachEnergy from the Energy Discard Pile", "which Pokemon, then which Energy",
                "Name the Energy type so only the Pokemon is a decision, or split it into two effects linked by id/ref (targeting-schema section 11.3).",
                effect.Id, null, out var outcome, out var pause)) return pause;

        int attached = 0;
        foreach (var t in outcome.Targets!.Targets)
        {
            if (!CandidateIds.TryDiscardEnergy(t.Id, out _, out var type)) continue;
            for (int i = 0; i < t.Count; i++)
            {
                if (!pile.Remove(type)) break;
                instance.AttachedEnergy.Add(type);
                attached++;
                ctx.Events.Emit(new EnergyAttached(PlayerId: recipient.Owner.PlayerId, InstanceId: instance.InstanceId, EnergyType: type, Source: "discardPile"));
            }
        }
        return EffectResult.ForTarget(instance.InstanceId, attached);
    }

    /// <summary>
    /// "Attach 3 different types of Energy from your discard pile to your Ancient Pokemon in any way you like" (Professor Sada): `differentTypes: true`, `amount` the most types, `target` the
    /// Pokemon that may receive them (a keyword such as "allSelf" narrowed by `filter`), `source: "discardPile"`. ONE decision: the player picks (Pokemon, type) pairs, at most one pair per
    /// type - which also decides which types are taken, and never offers a type the pile lacks. Energy of one type are interchangeable, so the player is never asked WHICH of them.
    /// A pile with fewer types than `amount` attaches what there is; no Pokemon to receive, or an empty pile, does nothing.
    /// </summary>
    private static EffectResult AttachDifferentTypes(ResolutionContext ctx, EffectData effect)
    {
        if (EffectTargets.For(effect.Target, "allSelf") is not QueryTarget baseSpec)
            throw new InvalidOperationException("AttachEnergy with differentTypes needs a target that selects several Pokemon (e.g. allSelf)");
        var player = ctx.State.Player(ctx.ActingPlayerId);
        var pile = player.EnergyDiscard;
        var types = EnergyTypes.Producible.Concat(new[] { "colorless", "dragon" }).Where(t => pile.Contains(t)).ToList();
        var pileTypes = pile.Distinct().Where(t => !types.Contains(t)).ToList();
        types.AddRange(pileTypes);
        var query = baseSpec.Query with { Filters = baseSpec.Query.Filters.Concat(TargetSpecs.DeckFilters(effect.Filter)).ToList() };
        var env = EnvOf(ctx);
        var recipients = TargetSelector.Evaluate(query, env).Candidates
            .Select(c => CandidateIds.TryPokemon(c.Id, out var raw) ? FindOnBoard(ctx, raw) : null)
            .Where(i => i != null).Select(i => i!).ToList();
        var shielded = recipients.Where(r => Shield(ctx, r)).ToList(); // a shielded Pokemon is not touched, and is reported
        recipients = recipients.Where(r => !shielded.Contains(r)).ToList();
        int most = Math.Max(0, IntOf(ctx, effect.Amount, 1));
        int total = Math.Min(most, types.Count);
        if (total == 0 || recipients.Count == 0) return EffectResult.ForCount(0);

        var pairs = types.SelectMany(t => recipients.Select(r => new Candidate(CandidateIds.EnergyAssign(r.InstanceId, t)))).ToList();
        var selection = new SelectionSpec
        {
            Cardinality = new DistributeCardinality(total, 1, true, true),
            SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller,
            Prompt = $"Choose {total} different types of Energy from your Energy Discard Pile and the Pokemon each goes to",
            PromptMessage = ChoicePrompt.Of("prompt.energy.types", PromptArg.Number("count", total)),
        };
        var energyQuery = new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { Zones.EnergyDiscard }), Owner = "self" };
        var spec = new QueryTarget(energyQuery, selection);
        var outcome = SelectGuarded(spec, new CandidateSet(pairs), env, ctx);
        if (outcome.IsPending) return EffectResult.Pause(ToPendingChoice(ctx, outcome.Request!));
        AnnounceSelection(ctx, spec, outcome, pairs.Count, effect.Id);

        int attached = 0;
        foreach (var t in outcome.Targets!.Targets)
        {
            if (!CandidateIds.TryEnergyAssign(t.Id, out var pokemonId, out var type)) continue;
            var host = recipients.FirstOrDefault(r => r.InstanceId == pokemonId);
            if (host == null || !pile.Remove(type)) continue;
            host.AttachedEnergy.Add(type);
            attached++;
            ctx.Events.Emit(new EnergyAttached(PlayerId: host.OwnerId, InstanceId: host.InstanceId, EnergyType: type, Source: "discardPile"));
        }
        return EffectResult.ForCount(attached);
    }

    /// <summary>Could this AttachEnergy do anything? Only a recovery from the Energy Discard Pile can be impossible (nothing qualifying in the pile). See <see cref="EffectPrimitive.CanResolve"/>.</summary>
    public static bool AttachEnergyCanResolve(ResolutionContext ctx, EffectData effect)
    {
        if (effect.Source != "discardPile") return true;
        if (effect.DifferentTypes == true) return ctx.State.Player(ctx.ActingPlayerId).EnergyDiscard.Count > 0;
        var filters = EnergyFilters(effect);
        var pile = ctx.State.Player(ctx.ActingPlayerId).EnergyDiscard;
        return pile.Distinct().Any(type => filters.All(f => Predicates.Evaluate(ctx.Registries, f, new PredicateSubject(null, null, type, pile.Count(e => e == type)))));
    }

    /// <summary>
    /// Could this MoveEnergy do anything? Some source Pokemon must hold Energy of a qualifying type AND there must be a different Pokemon to receive it - Dawn and
    /// Elemental Switch are not playable unless a Benched Pokemon has the Energy to move. A destination that is a reference to an earlier result is assumed fine.
    /// </summary>
    public static bool MoveEnergyCanResolve(ResolutionContext ctx, EffectData effect)
    {
        if (effect.Distribution != null) return true; // one of the per-type effects a "move all Energy in any way you like" is stored as: whether THIS type is there says nothing about the others
        // A source that is a reference names a Pokemon an earlier effect of THIS card has yet to choose, so nothing can be said about it before the card is played - exactly like a
        // reference destination below. It must not make the card unplayable (the board selector would read "ref:..." as an unknown keyword and find no source at all): the effect
        // is feasible, and simply moves nothing if the chosen Pokemon turns out to hold no matching Energy.
        if (KeywordOrRef.IsRef(effect.Source)) return true;
        var filters = EnergyFilters(effect);
        var sources = ResolveBoardSelector(ctx, effect.Source, effect.Filter, guarded: false);
        if (effect.Target != null)
        {
            var selected = DestinationPokemon(ctx, effect.Target);
            if (selected != null) sources = sources.Where(s => selected.Any(t => t.InstanceId == s.InstanceId)).ToList();
        }
        var destinations = DestinationPokemon(ctx, effect.Destination);
        if (destinations == null) return true;
        return sources.Any(src => HoldsQualifyingEnergy(ctx, src, filters) && destinations.Any(d => d.InstanceId != src.InstanceId));
    }

    private static bool HoldsQualifyingEnergy(ResolutionContext ctx, CardInstance host, IReadOnlyList<Predicate> filters)
    {
        var def = ctx.CardDB.Get(host.DefinitionKey);
        return host.AttachedEnergy.Distinct().Any(type =>
            filters.All(f => Predicates.Evaluate(ctx.Registries, f, new PredicateSubject(host, def, type, host.AttachedEnergy.Count(e => e == type), InPlay: true))));
    }

    /// <summary>Every Pokemon a destination could name right now (null when it cannot be known ahead of time, i.e. a reference).</summary>
    private static List<CardInstance>? DestinationPokemon(ResolutionContext ctx, EffectTarget? destination)
    {
        switch (EffectTargets.For(destination, "activeSelf"))
        {
            case SelfTarget:
                return ctx.State.Player(ctx.ActingPlayerId).FindInstance(ctx.SourceInstanceId) is { } self ? new() { self } : new();
            case QueryTarget q:
                return TargetSelector.Evaluate(q.Query, EnvOf(ctx)).Candidates
                    .Select(c => CandidateIds.TryPokemon(c.Id, out var raw) ? FindOnBoard(ctx, raw) : null)
                    .Where(i => i != null).Select(i => i!).ToList();
            default:
                return null;
        }
    }

    /// <summary>
    /// "They can't take any Energy from their Energy Zone to attach to ..." (Alolan Ninetales) covers EVERY way of taking Energy from the Zone -
    /// the once-a-turn attach AND effects such as Misty or Meltan's Amass - so the effect path asks the same Denials question the attach
    /// action does. Energy taken from elsewhere (the discard pile, another Pokemon) is not "from the Energy Zone" and is unaffected.
    /// </summary>
    private static bool EnergyZoneAttachDenied(ResolutionContext ctx, EffectData effect, CardInstance recipient)
    {
        if (effect.Source != "energyZone") return false;
        if (!Denials.CheckPlayer(ctx, DenialKinds.AttachEnergyFromZone, recipient.OwnerId, recipient).Blocked) return false;
        ctx.Events.Emit(new ActionDenied(Kind: DenialKinds.AttachEnergyFromZone, PlayerId: recipient.OwnerId, InstanceId: recipient.InstanceId));
        return true;
    }

    /// <summary>
    /// The multi-target forms of AttachEnergy (energy schema section 1): `distribution: "each"` attaches `amount` (default 1)
    /// to EVERY Pokemon the target query matches (narrowed by the effect's `filter`, e.g. only Grass Pokemon);
    /// `distribution: "playerChoice"` lets the controller split a `pool` of N units among them however they like
    /// - including all of it onto one Pokemon, which is why this is a `distribute` allocation, not a subset pick
    /// (targeting-schema section 7.1). Both pause only when a real decision exists.
    /// </summary>
    private static EffectResult AttachEnergyDistributed(ResolutionContext ctx, EffectData effect)
    {
        if (EffectTargets.For(effect.Target, "benchSelf") is not QueryTarget baseSpec)
            throw new InvalidOperationException("AttachEnergy with a distribution needs a target that selects several Pokemon (e.g. benchSelf)");
        var energyType = EnergyTypeToAttach(ctx, effect);
        if (energyType == null) return EffectResult.None;
        int pool = effect.Distribution == Distribution.PlayerChoice ? IntOf(ctx, effect.Pool, 0) : 0; // may come from an earlier effect (one Energy per heads)
        if (effect.Distribution == Distribution.PlayerChoice && pool <= 0) return EffectResult.None; // nothing to divide: no decision, no change

        var query = baseSpec.Query with { Filters = baseSpec.Query.Filters.Concat(TargetSpecs.DeckFilters(effect.Filter)).ToList() };
        var selection = effect.Distribution switch
        {
            Distribution.Each => new SelectionSpec { Cardinality = new AllCardinality() },
            Distribution.PlayerChoice => new SelectionSpec
            {
                Cardinality = new DistributeCardinality(pool, effect.PerRecipient),
                SelectionMode = SelectionModes.Choose,
                Chooser = SelectionModes.Controller,
                Prompt = $"Divide {pool} {energyType} Energy among your Pokemon",
                PromptMessage = ChoicePrompt.Of("prompt.energy.divide", PromptArg.Number("count", pool), PromptArg.Energy("energy", energyType)),
            },
            var other => throw new InvalidOperationException($"Unknown AttachEnergy distribution '{other}'"),
        };
        var spec = new QueryTarget(query, selection);
        var env = EnvOf(ctx);
        var candidates = TargetSelector.Evaluate(query, env);
        var outcome = SelectGuarded(spec, candidates, env, ctx);
        if (outcome.IsPending) return EffectResult.Pause(ToPendingChoice(ctx, outcome.Request!));
        AnnounceSelection(ctx, spec, outcome, candidates.Size, effect.Id);

        int perTarget = effect.Distribution == Distribution.Each ? Math.Max(1, IntOf(ctx, effect.Amount, 1)) : 1; // for a distribution, Count IS the units
        int total = 0;
        foreach (var target in outcome.Targets!.Targets)
        {
            if (!CandidateIds.TryPokemon(target.Id, out var raw) || FindOnBoard(ctx, raw) is not { } instance) continue;
            if (Shield(ctx, instance)) continue;
            if (EnergyZoneAttachDenied(ctx, effect, instance)) continue;
            int units = effect.Distribution == Distribution.Each ? perTarget : target.Count;
            for (int i = 0; i < units; i++)
            {
                instance.AttachedEnergy.Add(energyType);
                total++;
                ctx.Events.Emit(new EnergyAttached(PlayerId: instance.OwnerId, InstanceId: instance.InstanceId, EnergyType: energyType, Source: effect.Source ?? "effect"));
                if (effect.Source == "energyZone") ctx.Engine.EnergyAttachedFromZone(ctx.State.Player(instance.OwnerId), instance, energyType);
            }
        }
        if (effect.Id != null)
            ctx.Results[effect.Id] = new ResolvedResult { Targets = outcome.Targets, Origin = new ResultOrigin(query.Entity, query.Zone.Locations, query.Owner, ctx.ActingPlayerId) };
        return EffectResult.ForCount(total);
    }

    /// <summary>The types a "1 of the following at random" change picks from: the card's own `energyTypes`, or the eight Pokemon types (not Colorless, not Dragon).</summary>
    private static List<string> ChangeableTypes(EffectData effect) =>
        effect.EnergyTypes is { Count: > 0 } named ? named.Select(t => t.Camel()).ToList() : new List<string> { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal" };

    /// <summary>
    /// "Change the type of a random Energy attached to your opponent's Active Pokemon to 1 of the following at random: [G], [R], [W], [L], [P], [F], [D], or [M]" (Smeargle). `target` is the Pokemon
    /// (default "activeOpponent"); the Energy and the new type are both picked by the engine (the new type may be the old one). Nothing attached, nothing happens. Produces the Pokemon and 1 (or 0).
    /// </summary>
    public static EffectResult ChangeEnergyType(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "activeOpponent", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var pokemon = resolution.Instance;
        if (pokemon == null || pokemon.AttachedEnergy.Count == 0) return EffectResult.ForCount(0);
        var types = ChangeableTypes(effect);
        int which = ctx.Rng.IntRange(pokemon.AttachedEnergy.Count);
        string from = pokemon.AttachedEnergy[which], to = types[ctx.Rng.IntRange(types.Count)];
        pokemon.AttachedEnergy[which] = to;
        ctx.Events.Emit(new EnergyTypeChanged(PlayerId: pokemon.OwnerId, InstanceId: pokemon.InstanceId, From: from, To: to));
        RecheckHpAfterEnergyLeft(ctx, new[] { pokemon });
        return EffectResult.ForTarget(pokemon.InstanceId, 1);
    }

    /// <summary>
    /// "Change the type of the next Energy that will be generated for your opponent to 1 of the following at random" (Porygon-Z). `target` names whose Zone ("allOpponent" by default); the type is
    /// picked now and used for the Energy generated at the start of that player's next turn. A second change before then replaces the first.
    /// </summary>
    public static EffectResult ChangeNextEnergy(ResolutionContext ctx, EffectData effect)
    {
        var player = ResolvePlayerTarget(ctx, effect.Target, "allOpponent");
        var types = ChangeableTypes(effect);
        var type = types[ctx.Rng.IntRange(types.Count)];
        // With an Energy Preview the type to change IS the preview: both players see the new value and the Zone makes it at that player's next turn. Without one, it is held as an override.
        if (ctx.Engine.EnergyPreviewEnabled) EnergyZone.Set(player, type); else player.NextEnergyOverride = type;
        ctx.Events.Emit(new NextEnergyChanged(PlayerId: player.PlayerId, EnergyType: type));
        return EffectResult.None;
    }

    /// <summary>
    /// "Discard the Energy that has been generated in your Energy Zone. If you do, the next Energy is produced" (Rainbow Cave): the Energy waiting in the acting player's Zone goes to their Energy Discard Pile and the
    /// Zone makes the next one - one already queued behind it (more than one Energy a turn), otherwise a new random one. Does nothing, and cannot be used, when the Zone holds no Energy.
    /// </summary>
    public static EffectResult RerollNextEnergy(ResolutionContext ctx, EffectData effect)
    {
        var player = ctx.State.Player(ctx.ActingPlayerId);
        if (player.NextEnergy == null) return EffectResult.None;
        var discarded = player.NextEnergy;
        player.EnergyDiscard.Add(discarded); // a discarded Energy goes to the Energy Discard Pile, where Dragonair's Dragon's Blessing can take it from (issue 106)
        bool previewRolled = false;
        if (player.QueuedEnergy.Count > 0) { player.NextEnergy = player.QueuedEnergy[0]; player.QueuedEnergy.RemoveAt(0); }
        else if (ctx.Engine.EnergyPreviewEnabled) { player.NextEnergy = EnergyZone.Take(player, ctx.Rng); previewRolled = true; } // the next Energy is the previewed one, then a new preview is shown
        else player.NextEnergy = player.EnergyTypes.Count > 0 ? ctx.Rng.Pick(player.EnergyTypes) : null;
        ctx.Events.Emit(new EnergyZoneRerolled(PlayerId: player.PlayerId, Discarded: discarded, EnergyType: player.NextEnergy));
        if (previewRolled) EnergyZone.Announce(player, ctx.Events, EnergyZone.CauseRainbowCave);
        return EffectResult.None;
    }

    public static bool RerollNextEnergyCanResolve(ResolutionContext ctx, EffectData effect) => ctx.State.Player(ctx.ActingPlayerId).NextEnergy != null;

    /// <summary>
    /// Discards Energy from one or more Pokemon. The TARGET can now be several Pokemon (`allOpponent`:
    /// "discard a random Energy from anywhere on the opponent's board"), and the Energy itself is a real
    /// selection over (host, type) candidates with a multiplicity (targeting-schema §2, §7):
    ///   energyType: "all"       - every attached Energy (e.g. Thunderbolt)
    ///   energyType: "random"    - `amount` Energy chosen by the engine (seeded, replay-stable, never pauses)
    ///   energyType: "&lt;type&gt;"   - `amount: N` of that type, or `amount: "all"` of that type (Ember: 1 Fire)
    ///   energyType: "any"       - as above, over every type; the controller chooses when it matters
    ///   amount: "playerChoice"  - the controller picks any number from zero up to what is attached
    /// Returns the total discarded, so a later effect can read it back via {"ref": id, "of": "count"}
    /// (e.g. "deal 20 damage per Energy discarded"); RunEffectsResumable also records it in ctx.Results under the effect's id.
    /// One choice per primitive: if BOTH the target and the Energy need a decision, split it into two effects
    /// linked by id/ref (targeting-schema §11.3) - this throws rather than looping forever.
    /// </summary>
    public static EffectResult EnergyDiscard(ResolutionContext ctx, EffectData effect)
    {
        var hostsResolution = ResolveSpec(ctx, EffectTargets.For(effect.Target, "self"), effect.Id, deferAnnounce: true); // reported below, once nothing can pause
        if (hostsResolution.IsPaused) return EffectResult.Pause(hostsResolution.Pending!);
        // Which hosts are shielded is decided now, but REPORTED (EffectPrevented) only once nothing below can pause: a pause must not have emitted anything.
        var found = PokemonOf(ctx, hostsResolution.Targets);
        var hosts = found.Where(h => !IsProtectedFromEffects(ctx, h)).ToList();
        if (hosts.Count == 0) { hostsResolution.Announce?.Invoke(); ReportShielded(ctx, found, hosts); return EffectResult.None; }

        var env = EnvOf(ctx);
        var type = effect.EnergyType;
        bool amountAll = effect.Amount?.IsKeyword("all") == true;
        bool amountChoice = effect.Amount?.IsKeyword("playerChoice") == true;
        int n = IntOf(ctx, effect.Amount);

        // No Energy type named matches nothing (as before); "all"/"any"/"random" don't restrict the type; `energyTypes` restricts to several.
        var filters = EnergyFilters(effect);
        SelectionSpec selection;
        if (NamesNoEnergy(effect) || type is { IsAll: true } || amountAll)
            selection = new SelectionSpec { Cardinality = new AllCardinality() };
        else if (type is { IsRandom: true })
            selection = new SelectionSpec { Cardinality = new ExactlyCardinality(effect.Amount == null ? 1 : n), SelectionMode = SelectionModes.Random };
        else if (amountChoice)
            selection = new SelectionSpec { Cardinality = new PlayerChoiceCardinality(0, int.MaxValue), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller, Prompt = "Choose Energy to discard", PromptMessage = ChoicePrompt.Of("prompt.energy.discard") };
        else
            selection = new SelectionSpec { Cardinality = new ExactlyCardinality(n), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller, Prompt = "Choose Energy to discard", PromptMessage = ChoicePrompt.Of("prompt.energy.discard") };

        var query = new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { Zones.Attached }), Owner = "any", Filters = filters };
        var spec = new QueryTarget(query, selection);
        var candidates = NamesNoEnergy(effect) ? CandidateSet.Empty : TargetSelector.EvaluateEnergyOn(hosts, filters, env);
        if (!SelectSecondStage(ctx, spec, candidates, env, hostsResolution.Stage, "EnergyDiscard", "which Pokemon, then which Energy",
                "Split it into two effects linked by id/ref (targeting-schema section 11.3).",
                effect.Id, () => ReportShielded(ctx, found, hosts), out var outcome, out var pause)) return pause;

        // Discarded Energy leaves play for its owner's Energy Discard Pile, where recovery effects (Volkner, Flame Patch) can find it.
        var removedByHost = hosts.ToDictionary(h => h.InstanceId, _ => 0);
        var typesByHost = new Dictionary<string, HashSet<string>>();
        foreach (var t in outcome.Targets!.Targets)
        {
            if (!CandidateIds.TryAttachedEnergy(t.Id, out var hostId, out var energyType)) continue;
            var host = hosts.First(h => h.InstanceId == hostId);
            for (int i = 0; i < t.Count; i++)
                if (host.AttachedEnergy.Remove(energyType))
                {
                    removedByHost[hostId]++;
                    (typesByHost.TryGetValue(hostId, out var types) ? types : typesByHost[hostId] = new()).Add(energyType);
                    ctx.State.Player(host.OwnerId).EnergyDiscard.Add(energyType);
                }
        }

        int total = 0;
        foreach (var host in hosts)
        {
            total += removedByHost[host.InstanceId];
            ctx.Events.Emit(new EnergyDiscarded(PlayerId: host.OwnerId, InstanceId: host.InstanceId, EnergyType: ReportedType(effect, typesByHost.GetValueOrDefault(host.InstanceId)), Count: removedByHost[host.InstanceId]));
        }

        RecheckHpAfterEnergyLeft(ctx, hosts);
        return EffectResult.ForCount(total); // RunEffectsResumable records the count under this effect's id
    }

    /// <summary>Maximum HP can depend on the Energy attached (Serperior's Regal Bloom): a Pokemon that lost some may now carry more damage than HP. Called once every Energy of the effect has moved and been told.</summary>
    private static void RecheckHpAfterEnergyLeft(ResolutionContext ctx, IEnumerable<CardInstance> pokemon)
    {
        foreach (var mon in pokemon.ToList()) ctx.Engine.RecheckKnockout(mon.OwnerId, mon.InstanceId);
    }

    /// <summary>
    /// The Pokemon MoveEnergy may take from: the ones a board keyword names ("benchSelf"), or - for `{"ref": id, "of": "target"}` - the ones an earlier effect selected,
    /// REVALIDATED now (targeting-schema section 9): a Pokemon that has since been Knocked Out, or left the zone it was chosen from, is dropped, and a source that resolves to
    /// nothing moves nothing. The effect's `filter` (type / stage / name) narrows a referenced source exactly as it narrows a keyword one. Never asks anyone anything.
    /// </summary>
    /// <summary>
    /// "Move all Energy from this Pokemon to your Benched Pokemon in any way you like" (Lunala), one Energy type at a time (the loader stores the card as one effect per type - see
    /// CardDatabase.ExpandMoveAllEnergy): the controller divides the `pool` (default: every Energy of that type the source holds) among the destination Pokemon, all of it onto one or
    /// split between several. Nothing of the type on the source: no decision, no change. Pauses once, for the division, and only when there is more than one place to put it.
    /// With the same several Pokemon as `source` and `destination` ("move any amount of Energy from your Pokemon in play to your other Pokemon in any way you like", Delcatty: both "allSelf") the division
    /// IS the board afterwards: every Energy of the type is picked up and put where the player says, back where it was included. Only Pokemon that end up with more than they had are told as receiving.
    /// </summary>
    private static EffectResult MoveEnergyDistributed(ResolutionContext ctx, EffectData effect)
    {
        if (effect.EnergyType is not { IsType: true } named) return EffectResult.None; // (the loader expands "all" into one effect per type)
        string type = named.TypeName!;
        if (EffectTargets.For(effect.Destination, "benchSelf") is not QueryTarget destSpec)
            throw new InvalidOperationException("MoveEnergy with a distribution needs a destination that selects several Pokemon (e.g. benchSelf)");
        var found = MoveSources(ctx, effect);
        var hosts = found.Where(h => !IsProtectedFromEffects(ctx, h)).ToList();
        int available = hosts.Sum(h => h.AttachedEnergy.Count(e => e == type));
        int pool = effect.Pool == null || effect.Pool.IsKeyword("all") ? available : Math.Min(available, IntOf(ctx, effect.Pool, 0));
        if (pool <= 0) { ReportShielded(ctx, found, hosts); return EffectResult.None; }
        if (effect.PerRecipient is { } each) pool = Math.Min(pool, each * TargetSelector.Evaluate(destSpec.Query, EnvOf(ctx)).Size); // "1 each to 2 of your Benched Pokemon" with one Benched Pokemon: 1

        var selection = new SelectionSpec
        {
            Cardinality = new DistributeCardinality(pool, effect.PerRecipient), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller,
            Prompt = $"Divide {pool} {type} Energy among your Pokemon",
            PromptMessage = ChoicePrompt.Of("prompt.energy.divide", PromptArg.Number("count", pool), PromptArg.Energy("energy", type)),
        };
        var spec = new QueryTarget(destSpec.Query, selection);
        var env = EnvOf(ctx);
        var candidates = TargetSelector.Evaluate(destSpec.Query, env);
        var outcome = SelectGuarded(spec, candidates, env, ctx);
        if (outcome.IsPending) return EffectResult.Pause(ToPendingChoice(ctx, outcome.Request!));
        AnnounceSelection(ctx, spec, outcome, candidates.Size, effect.Id);
        ReportShielded(ctx, found, hosts);

        int moved = 0;
        if (Redistributes(effect))
        {
            int Has(CardInstance mon) => mon.AttachedEnergy.Count(e => e == type);
            var before = hosts.ToDictionary(h => h.InstanceId, Has);
            foreach (var host in hosts) host.AttachedEnergy.RemoveAll(e => e == type);
            foreach (var host in hosts) host.AttachedEnergy.AddRange(Enumerable.Repeat(type, outcome.Targets!.CountOf(CandidateIds.Pokemon(host.InstanceId))));
            foreach (var host in hosts.Where(h => Has(h) > before[h.InstanceId]))
            {
                int gained = Has(host) - before[host.InstanceId];
                moved += gained;
                ctx.Events.Emit(new EnergyMoved(PlayerId: ctx.ActingPlayerId, DestinationInstanceId: host.InstanceId, EnergyType: type, Count: gained));
            }
        }
        else foreach (var target in outcome.Targets!.Targets)
        {
            if (!CandidateIds.TryPokemon(target.Id, out var raw) || FindOnBoard(ctx, raw) is not { } destination) continue;
            if (hosts.Any(h => h.InstanceId == destination.InstanceId) || Shield(ctx, destination)) continue;
            int here = 0;
            for (int i = 0; i < target.Count; i++)
            {
                var host = hosts.FirstOrDefault(h => h.AttachedEnergy.Contains(type));
                if (host == null) break;
                host.AttachedEnergy.Remove(type); destination.AttachedEnergy.Add(type); here++;
            }
            if (here > 0) { moved += here; ctx.Events.Emit(new EnergyMoved(PlayerId: ctx.ActingPlayerId, DestinationInstanceId: destination.InstanceId, EnergyType: type, Count: here)); }
        }
        RecheckHpAfterEnergyLeft(ctx, hosts);
        // The primitive declares Targets | Count, so a reference to the receiving Pokemon must read something (as AttachEnergyDistributed does); the runner adds the Count.
        if (effect.Id != null)
            ctx.Results[effect.Id] = new ResolvedResult { Targets = outcome.Targets, Origin = new ResultOrigin(destSpec.Query.Entity, destSpec.Query.Zone.Locations, destSpec.Query.Owner, ctx.ActingPlayerId) };
        return EffectResult.ForCount(moved);
    }

    /// <summary>A distributed MoveEnergy whose source and destination are the same set of Pokemon: the Energy is redistributed among them.</summary>
    private static bool Redistributes(EffectData effect) => effect.Source != null && effect.Source == effect.Destination?.Keyword;

    private static List<CardInstance> MoveSources(ResolutionContext ctx, EffectData effect)
    {
        if (KeywordOrRef.IdOf(effect.Source) is not { } resultId) return ResolveBoardSelector(ctx, effect.Source, effect.Filter, guarded: false);
        var chosen = PokemonOf(ctx, ResolveSpec(ctx, new ResultReferenceTarget(resultId), null).Targets);
        var filters = TargetSpecs.DeckFilters(effect.Filter);
        return filters.Count == 0
            ? chosen
            : chosen.Where(i => filters.All(f => Predicates.Evaluate(ctx.Registries, f, new PredicateSubject(i, ctx.CardDB.Get(i.DefinitionKey), InPlay: true), ctx: ctx))).ToList();
    }

    /// <summary>
    /// Moves Energy between board positions. `amount: "all"` (Lt. Surge: every Lightning Energy from the
    /// bench onto a named Active) drains everything matching from EVERY qualifying source - no decision to
    /// make, unchanged from before. A finite `amount` (Staryu: 1 Water Energy from 1 of your Benched Water
    /// Pokemon) now goes through the same (host, energyType) Energy-candidate selection EnergyDiscard
    /// already uses (targeting-schema §2's multiset identity, `energy:&lt;hostId&gt;:&lt;type&gt;`): with
    /// only one qualifying host it auto-resolves exactly as it always did (§7.3 - no real decision exists),
    /// but with two or more qualifying hosts it now raises a real PendingChoice for the controller, instead
    /// of silently draining whichever host came first in bench order. That was the bug: Staryu's own text
    /// ("1 of your Benched Water Pokemon") names a choice the old fixed-iteration loop never actually
    /// offered when more than one Benched Water Pokemon held Water Energy.
    ///
    /// `filter` (the same Dictionary&lt;string,string&gt; shorthand AttachEnergy's distribution and
    /// Search/Discard's deck filter already use, via TargetSpecs.DeckFilters) narrows which Pokemon count as
    /// sources by their OWN type/stage/etc, via ResolveBoardSelector - independent of what Energy happens to
    /// be attached to them (Staryu's "Benched Water Pokemon" is a Pokemon-type filter, not an energy-type
    /// filter, and the two must not be conflated).
    ///
    /// Hosts are still resolved via ResolveBoardSelector (a FIXED selector - "benchSelf" etc - never itself
    /// raises a PendingChoice), so unlike EnergyDiscard there is no dependent-choice hazard here: the only
    /// possible pause is the Energy selection below.
    /// </summary>
    public static EffectResult MoveEnergy(ResolutionContext ctx, EffectData effect)
    {
        if (NamesNoEnergy(effect)) return EffectResult.None; // matches nothing, as before
        if (effect.Destination == null) return EffectResult.None;
        if (effect.Distribution == Distribution.PlayerChoice) return MoveEnergyDistributed(ctx, effect);

        // Some cards move ALL matching Energy from ONE chosen source (Genome Converter Y).
        // The loader requires a fixed destination, so the source is the only possible decision.
        var sourceResolution = effect.Target == null ? null : ResolveSpec(ctx, EffectTargets.For(effect.Target, "self"), null, deferAnnounce: true);
        if (sourceResolution?.IsPaused == true) return EffectResult.Pause(sourceResolution.Pending!);

        // WHERE it goes is an ordinary target, resolved first by the shared pipeline: a keyword ("activeSelf", "self"), a {ref}, or a canonical
        // query the player chooses from ("1 of your Benched Pokemon" - Swanna, Mismagius). A choice here pauses and resumes like any other, and the
        // chosen recipient is recorded under the effect's id for later effects to reference. Nothing has moved yet, so re-running is safe.
        var destResolution = ResolveSingleTarget(ctx, effect.Destination, "activeSelf", effect.Id, deferAnnounce: true); // reported below, once nothing can pause
        if (destResolution.IsPaused) return EffectResult.Pause(destResolution.PendingChoice!);
        var destination = destResolution.Instance;
        if (destination == null) { destResolution.Announce?.Invoke(); return EffectResult.None; }

        // Shielded sources are dropped now and reported only once nothing below can pause (see EnergyDiscard).
        var found = MoveSources(ctx, effect);
        if (sourceResolution != null)
        {
            var selected = PokemonOf(ctx, sourceResolution.Targets);
            found = found.Where(s => selected.Any(t => t.InstanceId == s.InstanceId)).ToList();
            sourceResolution.Announce?.Invoke();
        }
        var unshielded = found.Where(h => !IsProtectedFromEffects(ctx, h)).ToList();
        var hosts = unshielded.Where(h => h.InstanceId != destination.InstanceId).ToList();
        if (hosts.Count == 0) { destResolution.Announce?.Invoke(); ReportShielded(ctx, found, unshielded); return EffectResult.None; }

        var env = EnvOf(ctx);
        bool moveAll = effect.Amount?.IsKeyword("all") == true;
        var filters = EnergyFilters(effect);
        var selection = moveAll
            ? new SelectionSpec { Cardinality = new AllCardinality() }
            : effect.EnergyType is { IsRandom: true }
            ? new SelectionSpec { Cardinality = new ExactlyCardinality(IntOf(ctx, effect.Amount, 1)), SelectionMode = SelectionModes.Random } // "a random Energy": the engine picks, seeded, never pauses
            : new SelectionSpec
            {
                Cardinality = new ExactlyCardinality(IntOf(ctx, effect.Amount, 1)),
                SelectionMode = SelectionModes.Choose,
                Chooser = SelectionModes.Controller,
                Prompt = "Choose which Pokemon to move Energy from",
                PromptMessage = ChoicePrompt.Of("prompt.energy.move-from"),
            };

        var query = new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { Zones.Attached }), Owner = "any", Filters = filters };
        var spec = new QueryTarget(query, selection);
        var candidates = TargetSelector.EvaluateEnergyOn(hosts, filters, env);
        if (!SelectSecondStage(ctx, spec, candidates, env, destResolution.Stage, "MoveEnergy", "which Pokemon receives the Energy, then which Energy moves",
                "Fix one of them (a keyword destination, or `amount: \"all\"`) or split it into two effects linked by id/ref (targeting-schema section 11.3).",
                effect.Id, () => ReportShielded(ctx, found, unshielded), out var outcome, out var pause)) return pause;

        int moved = 0;
        var movedTypes = new HashSet<string>();
        foreach (var t in outcome.Targets!.Targets)
        {
            if (!CandidateIds.TryAttachedEnergy(t.Id, out var hostId, out var energyType)) continue;
            var host = hosts.First(h => h.InstanceId == hostId);
            for (int i = 0; i < t.Count; i++)
                if (host.AttachedEnergy.Remove(energyType)) { destination.AttachedEnergy.Add(energyType); moved++; movedTypes.Add(energyType); }
        }

        if (moved > 0)
            ctx.Events.Emit(new EnergyMoved(PlayerId: ctx.ActingPlayerId, DestinationInstanceId: destination.InstanceId, EnergyType: ReportedType(effect, movedTypes), Count: moved));
        RecheckHpAfterEnergyLeft(ctx, hosts);
        return EffectResult.ForTarget(destination.InstanceId, moved);
    }

    /// <summary>
    /// The Energy type an EnergyDiscarded / EnergyMoved reports: the one the card names, or - for a keyword ("random", "all", "any") - the type of the Energy that actually went,
    /// when they were all one type; null when they were of several types or none. An event never carries the keyword itself: readers such as the Battle Log take the
    /// field as an Energy type (Giratina ex's Dragon Impact, Miraidon ex's Legendary Drive, Team Rocket's Raticate ex's Thieving Incisors).
    /// </summary>
    private static string? ReportedType(EffectData effect, IReadOnlyCollection<string>? types)
    {
        if (effect.EnergyType is { IsType: true } named) return named.TypeName;
        return types is { Count: 1 } ? types.First() : null;
    }
}
