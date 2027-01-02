# The effect contract: adding a new primitive

An effect primitive is a name plus what it does. Everything else the engine needs to know about it is **declared once**, in
an `EffectPrimitive` descriptor (`src/PocketEngine/Effects/EffectRegistry.cs`; built-ins in `BuiltInPrimitives.cs`). Registries are **per database**: `CardDatabase.Registries` (effects, predicate checks, denial kinds, measures) belongs to one database and the engine that plays it, so a primitive registered by one test or one host reaches no other engine in the process.
`RulesEngine`, the loader and `Modifiers` ask the registry; none of them switch on effect names.

> **Pause exception (FlipCoins).** A primitive normally resolves its choice before any RNG draw or event. `FlipCoins` with a `CoinReroll` in play flips and reports first, then asks "flip again?". It stays resumable because the flipped coins are saved in `AttackOutcome.PendingCoins` with the paused frame: re-entering uses them instead of drawing again. Any new primitive that must ask AFTER randomness has to do the same, and prove it with a scripted-coin test (`RandomAndCopyTests`).

## Steps to add a primitive

1. **Write the method** `EffectResult MyEffect(ResolutionContext ctx, EffectData effect)` in a family file next to the others
   (`DamageEffects`, `EnergyEffects`, `CardEffects`, `PokemonEffects`, `StandingEffects`, `FlowEffects`, `AttackEffects`, `InformationEffects`, `InterceptEffects`) - or in your own code, since the helpers below are the public
   `EffectToolkit` and a registered primitive gets exactly what a built-in one does. Follow the shared conventions:
   - Resolve the Pokémon you act on with `ResolveSingleTarget(ctx, effect.Target, defaultKeyword, effect.Id)` (or
     `ResolveSpec` + `Unshielded(...)` for several). You then get, for free: targeting choices that **pause and resume**,
     `id`/`ref` recording, and **EffectPrevention** (an opponent's attack cannot touch a shielded Pokémon; you just see
     an empty target).
   - If the target resolution is paused, `return EffectResult.Pause(resolution.PendingChoice!)`. One real decision per primitive.
   - Return `EffectResult.ForTarget(id)` / `ForTarget(id, count)` (or `Count`) so later effects can `{ "ref": id, "of": ... }` you.
   - Pass `guarded: false` only for *reads* (a condition subject, a count) or when the primitive has its own protection
     (Damage: "damage is not an effect"; it is stopped by DamagePrevention inside `AttackDamage`).
   - Damage that comes from an attack goes through `AttackDamage.Apply`; never add weakness or modifiers by hand.
2. **Register a descriptor** in `BuiltInPrimitives.All()` (or call `db.Registries.Effects.Register` from your own code):

   | Field | Purpose | Default |
   |---|---|---|
   | `Type`, `Execute` | name and behaviour (required) | - |
   | `PhaseOf` | when it runs inside an attack: `Immediate` (after base damage), `PreDamage` (may void/alter damage; may pause for a choice like any other effect - it runs first, before any damage), `DamageBonus` (folded into the one damage hit) | `Immediate` |
   | `DamageBonus` | the number a `DamageBonus` effect adds (pure) | - |
   | `PassiveChannel` | lets it appear in a `passive` ability by naming the `ModifierChannel` it feeds | not passive |
   | `Validate` | load-time checks of *its own* fields; errors carry the card key and effect path | none |
   | `RequiresDuration` | the loader rejects the effect if `duration` is omitted (outside a passive ability) | false |
   | `MayPause` | the primitive can ask a player for a decision; promises to follow the pause contract below (the runner throws if an undeclared primitive pauses) | false |
   | `Produces` | which results the effect can leave under its `id`: `Targets`, `Count`, `Verdict` (`ResultKinds`). Every built-in declares it; the loader uses it to refuse references to results that are never produced, and the test suite fails a primitive that records a kind it did not declare | undeclared = any |
   | `SourceMayBeReference` | the effect may write `source` as `{"ref": id, "of": "target"}` (MoveEnergy) | false |
   | `PassiveTargetError` | for passive effects whose `target` is not simply "self" (Aerodactyl's denial binds the opponent): the target rule | self only |

A condition on any effect may read earlier results (`selected`, `ran`, `resultCount`, `triggered`, a reference `subject`, a reference `value`) and may use `negate` / `anyOf` / `allOf`; the runner's gate evaluates it for every primitive that does not set `OwnsCondition`. `ran` works for every effect with an `id`, whatever it declares in `Produces`. See `targeting-schema.md` section 21.

3. **Add tests.** If the primitive can pause, add a row to `PauseContractTests.Scenarios` - the generic checks then verify the pause contract for it. Nothing else in the engine should need to change; if something does, that is a gap in the contract -
   extend the descriptor rather than adding a type-name check. `ReviewedCardTests` registers throw-away primitives
   (a damage bonus, an attack-voiding primitive, a passive one) to prove this stays true.

## The pause contract (primitives that set `MayPause`)

A primitive pauses by returning `EffectResult.Pause(pending)`. The engine stores the question, waits, then **re-runs the primitive from its
first line** with the answer in `ctx.Choice` (see `docs/continuations.md`, "resume equivalence"). That is only correct if the first run left no trace.
So a primitive that can pause must:

1. **Decide first, act later.** Resolve every choice it needs (`ResolveSingleTarget` / `ResolveSpec` / `SelectGuarded`) *before* it changes
   state, emits an event, or draws randomness. Everything that pauses is above everything that acts.
2. **Not draw randomness before a pause.** A coin, a shuffle or a random pick made first would be made again on the re-run - a different
   result from the same seed. (`Damage`/`Heal`/`ApplyStatus` therefore test `chance` *after* their target is known.)
3. **Not emit events before a pause.** Including reports that look harmless, such as `EffectPrevented` for a shielded Pokémon:
   filter silently first, decide whether a choice is needed, and report only when the primitive is going to finish
   (`EffectToolkit.ReportShielded`).
4. **Raise at most one decision, and not after a random pick.** If both the Pokémon and the Energy need a choice, split into two effects
   linked by `id`/`ref`. A `random` selection followed by a decision in the same primitive is not allowed either: the re-run would draw again.
   Both are rejected at run time (`RejectDependentChoice`: `NotSupportedException` naming the primitive). A first stage that resolved with no real
   choice (one candidate) is fine, but its `TargetsSelected` report is held back (`deferAnnounce`) until the primitive knows it will finish.
5. **Read the answer through the guard.** `ctx.Choice` answers *one* decision. Take it with `SelectGuarded` (or, for the legacy deck choices,
   `ctx.ChoiceConsumed`) so an answer meant for an earlier effect is never read by a later, similar-looking one.
6. **Be ready to run again.** Re-running with the answer must produce exactly what running once with the answer supplied up front would have:
   same state, same events in the same order, same randomness.

Where pausing is **not** allowed at all: a `Reaction`'s `then` list and the branches of `FlipCoins` (nested continuation is out of scope), plus the dependent two-stage choices listed in `docs/hardening.md`. These are rejected **when the card database loads** (`PauseAnalysis`), never when the card is played. Declaring `MayPause` on a primitive does not change that - it only means
the primitive's *own* target or choice may need an answer when it runs at the top level of an effect list. `FlipCoins` itself pauses only
for its pinned target, before any coin is flipped.

**How it is checked.** `RunEffectsResumable` throws if a primitive without `MayPause` returns a pause. `PauseContractTests` runs, for every
scenario in its table, (a) the primitive up to its pause and asserts the game, the event log and the random-number counters are untouched, and
(b) pause-then-answer against answer-up-front and asserts identical state, events and randomness. A further test fails if a registered
primitive has no row in `PauseDocs.cs` (or has one that disagrees with its `MayPause`), so a new one cannot be forgotten. The table below is generated from those rows: add yours there and run the tests with `POCKET_UPDATE_DOCS=1`.

<!-- pause-table:begin (generated from PauseDocs.cs; POCKET_UPDATE_DOCS=1 rewrites it) -->
| Primitive | Can pause? | What it asks |
|---|---|---|
| `Damage`, `Heal`, `ApplyStatus`, `RemoveStatus`, `Reaction`, `DamageModifier` (instance-bound), `Denial` (Pokémon-bound), `DamagePrevention` (incoming), `EffectPrevention`, `CostModifier`, `RetreatCost`, `AttachTool` | yes | which Pokémon (a `choose...` target) |
| `FlipCoins` | yes | which Pokémon to pin - asked before the first coin |
| `AttachEnergy` | yes | which Pokémon; from the discard pile also which Energy; with `distribution: "playerChoice"` how to divide |
| `EnergyDiscard`, `MoveEnergy` | yes | which Energy (one decision; a chosen host or destination as well is rejected); with `distribution: "playerChoice"` how to divide one Energy type among the destination Pokémon |
| `Discard` | yes | which cards / Pokémon / Tool (whatever the canonical target selects) |
| `Switch` | yes | which Benched Pokémon replaces the Active (the controller or, e.g. Sabrina, the opponent) |
| `Search` | yes | which cards to take, from the deck or the discard pile (legacy `instance` choice) |
| `EvolveFromDeck` | yes | which Pokémon evolves (a `choose...` target); the evolution card itself is picked at random |
| `EvolveFromHand` | yes | which Pokémon evolves (a `choose...` target), then which card from the hand when different cards fit it |
| `ArrangeDeckTop` | yes | the order of the top cards of the deck looked at, your own or your opponent's (legacy `order` choice, shown to the chooser only) |
| `LookAtDeck` (with `take`) | yes | which of the cards looked at go into the hand (a legacy `instance` choice, shown to the chooser only) |
| `ChangeEnergyType` | yes | which of the opponent's Active Pokémon's Energy to change, when it is chosen |
| `ShuffleIntoDeck` | yes | which cards (a hand or discard-pile query, or Pokémon Tools in play) go back into the deck |
| `SwapWithDeck` | yes | which card in the hand is sent back to the deck (the card drawn in its place is random) |
| `ReturnPokemon` | yes | which Pokémon returns to the hand or deck (a `choose...` target) |
| `KnockOut` | yes | which Pokémon is Knocked Out (a `choose...` target) |
| `SetRemainingHp` | yes | which Pokémon's remaining HP is set (a `choose...` target) |
| `Devolve` | yes | which Pokémon devolves (a `choose...` target) |
| `CopyAttack` | yes | which attack to use as this attack (`copyFrom: "opponentHandAndDeck"` picks at random and asks nobody) |
| `Choose` | yes | which option, when two or more are on offer (a `mode` choice; the option's own effects may then ask, in a frame of their own) |
| `MoveDamage` | yes | which Pokémon the damage comes from; the receiving Pokémon is fixed (a chosen one is rejected at load) |
| `PutOnBench` | yes | which card (a `card` query, e.g. over a discard pile) goes onto the Bench |
| `Draw`, `ReturnTrainerToHand`, `KnockoutDestination`, `SearchRandom`, `TakeRandomFromOpponentDiscard`, `RevealDeck`, `VariableDamage`, `HpModifier`, `StatusDamageModifier`, `WeaknessMultiplier`, `EnergyMultiplier`, `CopySupporter`, `ForceNextCoin`, `EndTurn`, `CoinReroll`, `CoinModifier`, `ExtraRandomPick`, `CreateCard`, `RerollNextEnergy`, `ChangeNextEnergy`, `PreviousEvolutionAttacks`, `RevealHand`, `ShuffleHandIntoDeck`, `ShuffleDeck`, `ReduceDamage`, `SurviveKnockout`, `KnockoutPoints`, `EarlyEvolution`, `EvolvesAs`, `RepeatAttack`, `ToolSlots` | no | - |
<!-- pause-table:end -->

## Registering

`Registries.*.Register` adds a NEW name and throws if it is taken (a built-in, or an earlier registration), so a mod cannot silently change what `Damage` means. `EffectRegistry.Replace` / `PredicateRegistry.Replace` override on purpose and require the name to exist.

## Hidden information

`TargetsSelected` and `ChoicePending` over hand or deck cards carry an `audience` (one player id, or a list: the chooser plus the owner of a hand chosen from) and a `redact` list; for everyone else `selected` and `candidateCount` are removed. A `PendingChoiceView` for a viewer who may not see the offer has no options, candidates or cardinality and bounds of 0; the chooser's view adds `CardKeys` so a client can name cards that are in a deck. `StartGame` returns nothing; `PerformAction`'s `StateTransition` carries the SUBMITTER's view and projected events - ask `ViewFor(other)` / `GetLogFor(other)` for anyone else, `ViewFor(null)` is the host's whole table. `ViewFor`, `GenerateLegalActions`, `Save` and `PerformAction` throw `InvalidOperationException` before `StartGame` (`HasGame`).

## Saving a game

`RulesEngine.Save()` returns the whole game as JSON (`SaveGame`: the `GameState`, including the pending choice and the continuation frames
behind it, plus the RNG position); `RulesEngine.Load(json)` puts it into another engine built with the same cards and ruleset. This is legal at
any moment, including while a choice is pending, and the loaded game continues exactly like the original (`SaveLoadTests` plays real games, saves
at many points - every pending choice among them - and compares the rest of the game event for event).

Two rules keep that true for primitives and engine code alike:

* **Randomness goes through `IRandomProvider`**, whose `Snapshot()` / `Restore()` carry the stream position into the save. A new implementation must
  snapshot everything that decides its next number.
* **Cards the engine creates get their ids from `GameState.NewCard`** (`ci-<n>`, one counter per game, saved with it). `new CardInstance(...)` is for
  hand-built boards in tests and tools only (`ci-t<n>`), so the two id spaces cannot collide.

`Load` re-validates the executable data inside the save's tags (`SavedTagValidator`: reaction effects, denial kinds / scopes / filters, `appliesWhen` conditions) with the checks a card gets at load, before touching the engine.

State that matters to the rules therefore lives on `GameState` (or in a frame); anything kept in a field of the engine, a static, or a closure is
lost on Load. The event log is deliberately not saved - it is a history, not state.

## Invariants your primitive must keep

With `VerifyInvariants` on, the engine checks `GameInvariants` after every action. A primitive that moves cards must leave each card in exactly one place (a Trainer being played is tracked by its frame until it is discarded); creating a card goes through `GameState.NewCard` so ids stay unique; Special Conditions are applied to the Active Pokémon only (`ApplyStatus` fizzles on a Benched target), and a Pokémon with 0 HP must have been Knocked Out by the time the action returns. A failure is an engine bug, reported as `InvariantViolation` with every symptom listed.

## What the loader guarantees (so authors find mistakes at load, not mid-game)

Unknown effect `type` (case-sensitive, with a "did you mean" hint) · unknown JSON member (`"effect"` for `"effects"`) ·
duplicate card key (a copy-pasted id) · unknown ability `usage` · a `passive` ability holding a non-passive effect, a timed
effect or a foreign target · invalid `direction`/`binding`/`duration` on the primitives that declare validation ·
all the targeting checks from `targeting-schema.md` §15.

## Modifier channels

Standing adjustments are read through `Modifiers` (`Sum` for `OutgoingDamage`/`IncomingDamage`, `IsActive` for
`DamageImmunity`/`EffectImmunity`). A channel combines **stored tags** (left by an attack: Mr. Mime, Dugtrio, Giovanni) and
**passive abilities**, computed live from each Pokémon's current card. A new channel is an enum value plus one line in each
of those two methods.

## Where an effect came from

`ResolutionContext.Origin` is `Attack`, `Ability`, `Trainer` or `Other`. Weakness, "from attacks" modifiers, damage
prevention and effect prevention apply to `Attack` only.

## Standing prohibitions (Denial)

Anything of the form "X can't do Y" is the `Denial` primitive with a registered `DenialKind`, not a new primitive - see
`docs/denial-schema.md`. A new kind is registered in `DenialKinds` and asked about (`Denials.Check` / `CheckPlayer`) where the action is
performed and where legal actions are generated. Passive abilities are collected through `Modifiers.PassiveSources`, which also applies
ability denial, so a passive effect stops working the moment its holder loses its Abilities.

## Numbers that come from earlier effects (`IntOf`)

Any integer field an effect reads (`amount`, `coins`, `per.count`, `multiplier`-style counts) is read through
`EffectToolkit.IntOf(ctx, value, fallback)`, so an author may write `{"ref": "<id>", "of": "count"}` in place of a literal. A producer
(`FlipCoins`, `EnergyDiscard`, `MoveEnergy`, `Search*`, ...) exposes its count under its `id`; the loader rejects a dangling or
forward ref. Camerupt chains three: `FlipCoins(flips) -> EnergyDiscard(amount: ref flips, id discarded) -> VariableDamage(per ref discarded)`.
`EffectReferences.Of(effect)` is the single place that lists the ids an effect reads - a new field that can hold a ref must be added there.

## Attack ordering (`AttackPlan`)

`AttackPlan.Build(effects)` splits an attack's effects into BeforeDamage (PreDamage primitives, plus any producer whose id a damage
bonus reads, transitively), DamageBonuses and AfterDamage. Ordering is therefore derived from *dependencies*, not from per-card
special cases: a new bonus that reads `{"ref": x}` automatically pulls the producer of `x` in front of the damage. Each phase runs
through the same pausable runner, so a choice mid-way keeps earlier results and never re-rolls coins.

## Passive-only primitives and Energy counting

`PassiveOnly` on a descriptor makes the loader reject the primitive anywhere except a `passive` ability (`EnergyMultiplier`).
`EnergyAccounting.ProvidedEnergy` is the only place attack-cost payment counts attached Energy: it applies the `EnergyMultiplier`
channel (best-of, non-stacking; `filter` is checked against the host) so Serperior's Jungle Totem needs no special case in the engine.

## The Energy Discard Pile

`PlayerState.EnergyDiscard` is a list of Energy types. Energy goes there when discarded by `EnergyDiscard`, paid for a retreat, or
attached to a Pokémon that leaves play. `AttachEnergy` with `"source": "discardPile"` takes from it (Volkner, Flame Patch); the
selector exposes it as the `energyDiscard` zone with candidate ids `energy:discard:<player>:<type>`.

## Conditions, reactions, tools (see `docs/reaction-schema.md`)

* `Registries.Predicates` / `Registries.Measures`: the condition vocabulary is a table; a new check or measurable quantity is one registration. The loader validates every `condition`.
* `EffectPrimitive.OwnsCondition`: by default the engine skips an effect whose `condition` fails; opt out only if the primitive reads it itself.
* `EffectPrimitive.CanResolve`: lets a Trainer / Ability say it cannot do anything now, so it is not playable.
* New channels `RetreatCost`, `MaxHp`, `Reaction`; `Modifiers.PassiveSources` also reads the effects of an attached Tool.
* Reactions: `Reactions.Fire(ctx, event)` at the place something happens; reserved results `holder`, `attacker`, `attackDamage`.

## The typed schema

An effect's closed vocabularies are enums, parsed when the card loads - not strings compared in the engine: `status` (`StatusCondition`),
`energyType` (`EnergyChoice`: an `EnergyType`, or the keywords `all` / `any` / `random`), `direction`, `binding`, `duration`, `on` (`ReactionTrigger`),
`chooser`, `costType`, `distribution`, `gate`, `mode` (`FlipMode`), `tag` (`CardTag`), `remainder` (`DeckRemainder`), `copyFrom` (`CopySource`) and `onUnpayable` (`UnpayableAction`). They are written in card files exactly as before (camelCase words); a word that is
not one of them is refused at load with the list of allowed values. `status` on a cure may be omitted or written `"all"` (every condition).
`EffectData` and the other definition classes are **init-only** (`EffectData` is a record: use `with` to derive a variant). Still open
vocabularies, validated by the registries: `source` (its words differ per effect), `deny` (the Denial registry), and the board's Energy lists (`AttachedEnergy`, `EnergyDiscard`, an attack's
`cost`, a Pokemon's `types` / `weakness`), which hold Energy-type words. A `filter` has one table of keys (`FilterVocabulary`): the matcher and the load-time check read it, an effect that reads only some of the keys names them, and an unknown key or value is refused at load. A player measure that takes a name (`handCount:Sweet Honey`, `attackUses:Sweets Relay`) is a row of `MeasureRegistry.ParameterisedPlayerTable`; the name must be a card or an attack in the database, checked once everything is loaded.


## Result contract (what `Produces` promises)

`ResultContractTests` holds a table of scenarios, one or more per primitive that leaves a result, and checks for each: nothing is recorded that was not declared (every step, via `EffectRunner.VerifyProducts`); everything declared is recorded by at least one scenario (otherwise the loader would accept references that read nothing); the recorded results survive being written out and read back; and the runner marks the effect as having run. A primitive that produces a result must have a row, or an entry in the test's `NotCovered` list saying why - a new one cannot be added silently.
