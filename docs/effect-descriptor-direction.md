# Effect descriptors: where per-primitive facts live, and where they should converge

*Status: **decided — direction A** (project owner, 2026-11-07; Milestone 3 plan step 3.3). Nothing in this note changes behaviour. The refactor it describes is **not** part of Milestone 3: it is scheduled after the milestone closes, in the steps listed under "Recommendation".*

Everything the engine knows *about* an effect primitive (what it runs, which fields it reads, which of them may hold a reference, what it produces, whether and what it asks a player) is kept in more than one place. Milestone 3 added tests that keep the copies agreeing. This note records where each fact lives today, where the copies can still drift, and the direction to take when someone next touches this.

## Where each fact lives today

| Fact about a primitive | Where it lives | What keeps it honest |
|---|---|---|
| How it runs | `EffectPrimitive.Execute` | the whole test suite |
| What the loader checks | `EffectPrimitive.Validate` (plus the flags `ValidatesOwnPool`, `FilterIsPokemonChecks`, `SourceMayBeReference`, `DependentChoices`) | `UnsupportedPatternsTests` (one refusal per register row) |
| Which result kinds it produces | `EffectPrimitive.Produces` | `ResultContractTests` (a hand-written scenario per primitive); a guard test that no producer lacks a field row |
| Whether it can pause, and when it does | `EffectPrimitive.MayPause` and `AsksPlayer` (a delegate into `PauseAnalysis`) | `PauseContractTests`; `PauseDocs.Rows` is a second table of what each primitive asks, checked against `MayPause` |
| Which JSON fields it reads | **`EffectFields.Declared`** (a separate table; 31 primitives of 37) | `FieldAuditTests` against every real card, and the load check that refuses a field not in the row |
| Which fields can hold a reference | `EffectReferences.Of` (code over the members of `EffectData`) | the matrix's reflection test (a reference-holding member in no row fails) and its `EffectReferences` check |
| The generated card JSON schema and the field table in the authoring guide | rendered from the model types and `EffectFields` | the two "stale" tests |

**Where it can still drift.** Three places hold a copy of a fact that the descriptor could own: `EffectFields.Declared` (reads), `PauseDocs.Rows` (asks), and `EffectReferences.Of` (reference-holding fields). Each is protected by a test, so drift fails the build, but a person adding a primitive still writes the same fact up to three times, and a fourth (`ResultContractTests.Rows`) is a scenario rather than a copy.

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
