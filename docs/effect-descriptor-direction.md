# Effect descriptors: where per-primitive facts live, and where they should converge

*Status: **decided — direction A** (project owner, 2026-11-07; Milestone 3 plan step 3.3). **Carried out** in November 2026 (see "What was done" at the end): the field lists and the pause-table entries now live on the descriptors; two of the four steps were changed on the way, and why is recorded there. Nothing in this note changes behaviour.*

Everything the engine knows *about* an effect primitive (what it runs, which fields it reads, which of them may hold a reference, what it produces, whether and what it asks a player) is kept in more than one place. Milestone 3 added tests that keep the copies agreeing. This note records where each fact lives today, where the copies can still drift, and the direction to take when someone next touches this.

## Where each fact lives today

| Fact about a primitive | Where it lives | What keeps it honest |
|---|---|---|
| How it runs | `EffectPrimitive.Execute` | the whole test suite |
| What the loader checks | `EffectPrimitive.Validate` (plus the flags `ValidatesOwnPool`, `FilterIsPokemonChecks`, `SourceMayBeReference`, `DependentChoices`) | `UnsupportedPatternsTests` (one refusal per register row) |
| Which result kinds it produces | `EffectPrimitive.Produces` | `ResultContractTests` (a hand-written scenario per primitive); a guard test that no producer lacks a field row |
| Whether it can pause, and when it does | `EffectPrimitive.MayPause` and `AsksPlayer` (a delegate into `PauseAnalysis`); what it asks and where it sits in the generated pause table: `EffectPrimitive.PauseDoc` | `PauseContractTests`; a test that `PauseDoc.Asks` is set exactly when `MayPause` is; the frozen copy of the table |
| Which JSON fields it reads | `EffectPrimitive.Reads` (`null` = not audited: 55 of the 60 built-ins state it; the other five are passive-only) | `FieldAuditTests` against every real card, the load check that refuses a field not in `Reads`, and the frozen copy of the field table |
| Which fields can hold a reference | `EffectReferences.Of` (code over the members of `EffectData`) | the matrix's reflection test (a reference-holding member in no row fails) and its `EffectReferences` check |
| The generated card JSON schema and the field table in the authoring guide | rendered from the model types and `EffectFields` | the two "stale" tests |

**Where it could drift (as the note was written; the table above is the state after the work).** Three places held a copy of a fact that the descriptor could own: `EffectFields.Declared` (reads), `PauseDocs.Rows` (asks), and `EffectReferences.Of` (reference-holding fields). Each was protected by a test, so drift failed the build, but a person adding a primitive wrote the same fact up to three times, and a fourth (`ResultContractTests.Rows`) is a scenario rather than a copy. Now only `EffectReferences.Of` remains outside the descriptor, deliberately.

## The three directions

**A. Grow `EffectPrimitive` to carry the facts declaratively, and derive the tables from it.** The descriptor gains `Reads` (the fields it takes), `ReferenceFields` (which of them may hold a reference) and a structured `Asks` (what it asks, with the text `PauseDocs` shows); `EffectFields.Declared`, `EffectReferences`, `PauseAnalysis`, `PauseDocs` and the schema are then computed from the descriptors. One place to write a new primitive.

**B. Keep the tables and add a consistency test per pair.** Cheapest, and already half done (the audit, the reflection test, the `MayPause` check). The cost is that every new fact needs a new test, and a new primitive still means several edits.

**C. Typed effect classes instead of one `EffectData` record.** The strongest answer (a field that does not belong cannot be written), and the most disruptive: it rewrites the card format, the loader, the save format and every test that builds an `EffectData`.

## Recommendation: A, in small steps

The project already enforces this idea in two places (the pause table, and `Produces`), so A is the direction the code is already going; B is what keeps it safe while it moves; C is not worth its cost for a rules engine whose card data is the contract. In order, each step a separate change that leaves the golden logs and `DocsTests` unchanged:

1. **Move `EffectFields.Declared` onto the descriptors** (a `Reads` array), starting with the three Energy primitives as a pilot, and make `EffectFields.Declared` a view over the registry. The audit test still runs against every real card; the generated field table must not change by one byte.
2. **Derive `EffectReferences` from a `ReferenceFields` list** on the descriptor, so the matrix's reflection test becomes a check that the lists are complete rather than the only place the fact exists.
3. **Fold `PauseDocs.Rows` into `Asks` text on the descriptor.** The page `hardening.md`/`continuations.md` shows must not change.
4. Only then consider retiring `ResultContractTests.Rows` in favour of the composition matrix, which already runs every read site against every situation.

**What would make us stop and reconsider:** a step that needs a golden regenerated, or a descriptor that must exist before the registry has been built (primitives registered from outside the engine are the case to check first).

**For Milestone 3:** nothing here is required. The milestone's exit criteria are met by the tests described above, which are exactly the "B" safety net this direction depends on.

## What was done

The four steps were carried out as one change per step (a batch of about ten rows at a time for the field lists), each leaving the golden logs, the schema, the generated pages and `data/cards-desugared` byte-identical and never using `POCKET_UPDATE_DOCS=1` to pass. Because a table derived from the descriptors can only agree with itself, a step that derives a generated table also needs a check that does not read it: two checked-in copies of the generated tables (`src/PocketEngine.Tests/frozen/field-table.md` and `pause-table.md`, never rewritten by `POCKET_UPDATE_DOCS`; `FrozenTablesTests`), plus the behavioural tests (`PauseContractTests`, `PauseLoadTests`, `ResultContractTests`, the loader's refusal tests). Each step was also mutation-checked: dropping one field or reword one entry makes a test fail.

1. **Done: `Reads` on the descriptor.** `EffectPrimitive.Reads` (`null` means not audited, which is also the default for a primitive registered from outside the engine or built by hand in a test). `EffectFields.Declared` is gone; `EffectFields.RowFor`, `Unread`, `Markdown` and `TakenBy` take the registry. `EffectRegistry.Replace` takes the replacement's `Reads` as it stands, so a replacement that states none is unaudited (pinned by a test). Also removed on the way: a dead duplicate `MoveDamage` row that the second silently overwrote. The five primitives with no `Reads` (`CoinModifier`, `CoinReroll`, `EnergyMultiplier`, `HpModifier`, `PreviousEvolutionAttacks`, all passive-only) are pinned by name in `FrozenTablesTests`, so one joining or leaving that set is a visible change; auditing them would change the generated field table and is a separate decision.
2. **Changed: `EffectReferences` stays a generic walker; no `ReferenceFields`.** The walker is schema-level on purpose (a new primitive "gets both for free"), and deriving it from a per-primitive list would leave a primitive registered from outside the engine with no list, so the loader and `AttackPlan` would not see its references: a silent hole. The completeness check this step was meant to produce already exists at the schema level: `CompositionMatrixTests` fails on any reference-holding `EffectData` member that is in no matrix row, and checks `EffectReferences` sees every site. A third test relating `Reads` to the walker could only restate those two. What no test does is run each primitive with a `{ref}` in each field its `Reads` lists (the matrix uses one sample reader per site); that is a possible future probe, judged not worth its cost now.
3. **Done: pause-table entries on the descriptor.** `EffectPrimitive.PauseDoc` (`PauseDocEntry`: position in the table, what it asks, optional note) replaces `PauseDocs.Rows`, which is deleted; `PauseDocs.Markdown(registry)` builds the page (neighbours with the same `Asks` share a row, primitives that never pause form the last row). A primitive registered from outside the engine may leave it `null` and is then not on the page (tested). The first `DocsTests` check ("every primitive is in a row that agrees with `MayPause`") would now be circular, so it is replaced by "`Asks` is set exactly when `MayPause` is", plus the frozen copy and `PauseContractTests`, which exercise real pauses.
4. **Dropped: `ResultContractTests.Rows` stays.** It runs each producing primitive and checks that what it records equals what `Produces` declares, and that the results survive a save and reload. The composition matrix has no per-primitive rows; it checks reference sites against kinds of result. They test different things, so the matrix cannot replace the rows, and `Produces` was already on the descriptor, so there was nothing to move. `ResultContractTests.Rows` is the independent check on `Produces`.

Not changed, by decision: `Execute` and `Validate` stay on the descriptor as they were, and the `*Asks` and `*DependentChoices` functions in `PauseAnalysis` are still referenced from the descriptors as before (making `Asks` structured is possible later work, not part of this).
