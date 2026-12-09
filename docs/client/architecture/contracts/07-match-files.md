# 7. Match File and Compatibility Contract

**Status:** Approved working baseline, 2026-11-17; D4 direction accepted and player-facing statement recorded 2026-11-18
**Owner:** Application team; engine team owns the recording and save formats
**Related:** Session (3), Lifecycle and diagnostics (8)

## 1. Purpose

State honestly what a `.pocketmatch` file is and promises, protect the client from hostile files, and keep durable-replay ambitions out of scope until someone needs them.

## 2. What the formats are today

| Layer | Owner | Shape |
|---|---|---|
| `SaveGame` | Engine | Version 5. Whole `GameState` (including pending choice and continuations) plus RNG state and a compatibility section. Strict: any other version is refused by name. Has no event history. |
| `RecordedGame` | Engine | Version 1. Opening setup, accepted actions, expected outcome and final-state hash. Replay re-applies actions and verifies. |
| `LocalMatchFile` | Application | Version 1. Two seat controllers, optional MCTS settings, and the **recording as an embedded JSON string**. |

**MFL-1 [now]** Document the consequence plainly: **resume is replay from the opening.** The client does not use `SaveGame` for `.pocketmatch`. Resume and executable replay are therefore the same mechanism today, and a resumed match regenerates its full event history (an advantage over a state snapshot).

The trade-off for D4:

| | Recording (current) | Engine `SaveGame` |
|---|---|---|
| Cost | O(actions) to rebuild | O(1) |
| History after resume | Complete | None |
| Breaks when | Any behaviour or content change that diverges a replay | Schema, ruleset or content identity change |
| Contains hidden info | Yes (seed and both decks) | Yes |

**Resume is a promise within a compatible environment.** With unchanged relevant engine behavior and matching formats/data/RNG identities, recordings should reconstruct consistently; engine ownership does not introduce client-side rules drift. A behavior-changing engine fix or a card-data change can make a saved match unopenable, but a release does not deliberately invalidate files just because its application version changed. D4 accepts no cross-release resume or years-long replay guarantee. The [player-facing statement](../../client-match-files.md#compatibility-across-updates) records that expectation; identifiable internal bundles and future producing-build metadata support investigation without guaranteeing recovery.

## 3. Trust model for files

**MFL-2 [now]** A match file is untrusted input. The player is not adversarial (see README trust model). Hidden information in a save is a privacy note for sharing files, not a security boundary.

## 4. Limits (new; current code has none)

Today `LocalMatchFile.ReadAsync` calls `File.ReadAllTextAsync` with no size check, and `MctsOptions` from the file is validated only for lower bounds (`Iterations`, `Determinizations`, `Threads` ≥ 1), so a crafted file can request unbounded search work or threads on resume.

**MFL-3 [next P6]** Check file size before reading. Proposed starting limits, to be tuned from real recordings: file ≤ 8 MiB; embedded recording ≤ 8 MiB; actions ≤ 20,000; JSON depth ≤ 64.
**MFL-4 [next P6]** Clamp search settings on load to the ranges the client's own UI can produce (proposed: `Iterations` ≤ 100,000; `Determinizations` ≤ 64; `Threads` ≤ `Environment.ProcessorCount`; `TimeBudget` ≤ 60 s). Reject, do not silently clamp, files outside the range.
**MFL-5 [now]** Never use runtime type-name deserialization. Polymorphic actions use explicit discriminators (as `ActionJson` does).
**MFL-6 [next P6]** Load into an isolated temporary object; only a fully validated and replay-verified result may replace the active match, and the old session is invalidated first (SES-20).
**MFL-7 [now]** Duplicate IDs, invalid enums and numeric ranges are validated before use.

## 5. Atomic save

**MFL-8 [now]** Write to a temporary file in the same directory, then `File.Move(..., overwrite: true)`. This exists. A failed save never alters the live session or the previous file.
**MFL-9 [next P6]** Flush the temporary file to disk before the move.

## 6. Compatibility

**MFL-10 [next P6]** Replace the hard-coded "current and previous ruleset" in `MatchController.RulesFor` / `Program.cs` with a registry keyed by ruleset ID that lists the rulesets the client can play. A file whose ruleset ID is not in the registry is reported as incompatible, not guessed at.
**MFL-11 [now]** The current engine requires supported formats, matching ruleset ID/hash, full card database identity/hash and RNG identity, then replay verification. Do not promise compatibility across releases or reject solely because the application release number differs. The current whole-database hash can change for unused-card additions or localized text. D4 now approves replacing that card gate with versioned match-scoped gameplay dependency identity; this is planned engine/App work, not today's file format. See the [accepted boundary and regression cases](../decision-register.md#approved-identity-boundary-and-implementation-acceptance).
**MFL-12 [next P6]** The user is told which of these failed: unsupported version, missing content, incompatible ruleset, corrupt file, invalid payload, replay diverged, I/O failure. The current messages already separate several of these; make them stable codes with localized text.
**MFL-13 [now]** Unknown required fields or versions are rejected; unknown optional fields may be ignored when safe.

## 7. Replay

**MFL-14 [now]** Executable replay verifies the recording through the engine, then plays read-only. Re-applying actions on step is a known cost; add frame caching only if measurement shows a problem.
**MFL-15 [gated on D4/D8]** Archival replay (a stored, viewer-redacted event stream viewable without the engine) and post-game reveal policy are not started until the team states the user need ("keep matches for years", "share replays"). If adopted, they get their own versioned format and redaction tests.

## 8. Diagnostic bundle

A diagnostic bundle is a different artifact from a match file (extension `.pocketdiag`), built from the session's admitted-action journal or the engine's diagnostic export when the engine has faulted (SES-24, D18), with a manifest and an explicit warning that it may contain both players' private information. See contract 8. It is never accepted by Resume or Open replay.

## 9. Autosave

**[gated]** Not adopted. If it is: rolling decision-boundary saves, last-N retention, never overwrite manual saves, same privacy warning.

## 10. Required tests

Golden fixtures for each supported file version (the engine already has `SaveCompatTests` and a version-one fixture). Oversize, over-limit and deep-nesting rejection. Out-of-range search options rejected. Failed save preserves previous file and live match. Failed load never replaces a healthy session. Ruleset registry: known and unknown IDs. Replay divergence message. Fuzz of malformed lengths, duplicates and enums.
