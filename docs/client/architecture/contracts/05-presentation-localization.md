# 5. Presentation and Localization Contract

**Migration scope — 2026-12-04:** D19/D20 and the [cross-platform roadmap](../../roadmap/cross-platform-client-roadmap.md) govern the new Avalonia UI. Existing engine/App/Presentation authority/privacy/token invariants remain. WinForms controls, Bitmap/GDI ownership and UIA evidence below describe the legacy adapter. Apply [the packet's shared contracts](../../../../pocket-engine-client-design-package/docs/index.md) for the new renderer, platform lifecycle, exact fonts and artwork budgets; screen-reader/full-keyboard/announcement obligations are deferred without dropping cancellation, state clarity or semantic test identities.


**Status:** Approved working baseline, 2026-11-17; D3 `es`/English fallback, C1 focus and language-independent engine/protocol direction accepted 2026-11-18
**Owner:** Application/client team
**Replaces:** Platform-neutral presentation, Localization (second draft)
**Related:** Application architecture (1), Offers (2), Session (3), Image ownership (6)

## 1. Purpose

Define what a viewer may see and how it is described: platform-neutral models, hidden-information safety, semantic values, and the path to localized text. Localization is staged because only the first stage is cheap and irreversible; the rest depends on a product decision.

## 2. Where the code is today

- P1b places immutable records, intents, semantic enums, `AllocationView`, `ChoiceAnswer` and typed message arguments in the .NET-only `PocketEngine.Presentation` assembly. `PresentationAdapter` in App maps engine values and responses explicitly, preserving identifiers and quantities for engine admission.
- App's projector, `MatchText`, history and controller use one `EnglishTextResolver` with explicit, read-only culture. Models retain rendered English for existing controls alongside message references. Canonical IDs and content text are data arguments; engine prompts/options remain English fallback. Windows chrome remains in Client.
- `ActionRole` replaces action flags; Client no longer imports engine types in `ChoiceEditor`, `DecisionPanel` or `MatchRenderer`. Catalogs, language selection, translation delivery and full InteractionModel extraction remain later work.
- The assembly enforces type separation; hidden-information safety still requires viewer-scoped projection, the runtime `RequireViewer` guard and leakage tests. A type boundary alone cannot guarantee redaction.
- Card data already carries Spanish text through `LocalizedText`. Engine prompts and option labels in effect data are English literals.
- Update 2026-12-11 (Spanish prompts and Battle Log): the resolver words each key in the culture's language from a catalog, `data/locales/messages.<language>.json`, embedded in App (`MessageCatalog`); a key the catalog lacks is said in English, and a catalog naming an unknown key or other placeholders is refused when read. `es` words every message (choice prompts, the Battle Log, offers, refusals, controller notices) and names Energy types, Special Conditions, win reasons and entity kinds. Every choice the engine raises carries `PendingChoice.PromptMessage` (a key such as `prompt.switch-active` with typed arguments; card-data prompts keep every locale they were written in) next to its English `Prompt`; it is presentation only and never saved, so saves, hashes and recordings are unchanged. History rows carry card, attack and Ability names as `LocalizedNameArgument`s, so `MatchHistory.Localize` and `MatchController.ProjectLocale` word the whole log, the cue and the open decision again in another language. Player ids and names the card data has only in English stay English.
- Update 2026-12-22 (Milestone 6 G1): the catalog has a `texts` section, the Spanish for questions and answers that a card file writes in English only, keyed by that English. Text in the card file comes first, then `texts`, then the English. This gives a reviewed card its Spanish without changing its file. A choice also carries its `Source`, the card and the attack or Ability that asks, derived from the waiting effect and never saved.

## 3. Principles

**PRS-1 [next P1b]** Presentation types live in `PocketEngine.Presentation` (APP-2), so engine and platform types cannot appear in them.
**PRS-2 [now]** Projection is viewer-specific at the source. Hidden identity is excluded when the model is built; controls do not hide it afterwards. `BattlefieldProjector.RequireViewer` already rejects unredacted input; keep that guard.
**PRS-3 [now]** Models are immutable records, deterministic for the same snapshot and viewer, and never mutate state or consume randomness.
**PRS-4 [next P3]** Presentation never decides legality. Valid-target highlighting is derived by correlating current offers or the choice spec with visible entity IDs. P3 removes projected Tool-capacity logic (T2), local response-submittability checks (T5) and view-owned semantic selection/drafts (T6). Editors may show advisory counts and enforce structural safety, but incomplete/illegal drafts reach the engine dry-run query. Only its current token/generation result controls submission availability. App renders typed validation codes/arguments through MessageRef and English fallback; engine diagnostic prose is not a localization protocol.
**PRS-5 [next P5]** Developer inspection is a separate capability and model, off by default, visibly marked, and not reachable by toggling a player-facing property.
**PRS-6 [now]** Unknown information is an explicit unknown/anonymous state with only the count or shape the rules allow.

## 4. Typed semantic values

**PRS-7 [next P1b]** Replace strings with presentation-owned types: `EnergyType`, `StatusCondition`, `ActionRole` (attack, retreat, attach, play, end turn…), `ChoiceKindView`, `TurnPhaseView`, `WinReason`. Flags like `IsRetreat`, `IsAttack`, `PlaysToTrainerZone` become one `ActionRole`.
**PRS-8 [next P1b]** Presentation defines its own response and intent shapes (`ChoiceAnswer`, intents carrying IDs). The App maps them to engine `ChoiceResponse` and actions. Engine types stop at the App boundary.

## 5. Text: three stages

| Stage | Content | When |
|---|---|---|
| **L0** | Typed values (PRS-7). App-authored text (history rows, refusal text, action labels, announcements) is a `MessageRef(key, typed args)` rendered by a single English resolver. Culture is an explicit input. | Phase 1b onward; cheap, do now |
| **L1** | Message catalogs per domain, catalog validation (duplicate keys, placeholders), English fallback and missing-key reporting | Plumbing accepted by D3 on 2026-11-17; Phase 4, independent of translation completeness |
| **L2** | Pseudo-localization/layout validation, plural/select rules and incremental translated content | Validate layout in Phase 4 independently of translation completeness. `es` C1 content is delegated to another team; `ja`, `it`, `de` content reviewed after the first Spanish C1 batch. Regional variants are excluded |

**PRS-9 [next P1b, L0]** App-authored player-facing text is produced through `MessageRef` and one resolver. No sentence is built by concatenating fragments, and display strings are never parsed, compared or used as keys.
**PRS-10 [next P6, D4]** Display text is never part of identity: not in event IDs, action IDs, tokens, saves or recordings.

Scope review, 2026-11-25: the broad saves/recordings guarantee activates with the already-planned D4 identity migration in P6. Current full-database compatibility hashes still include display fields (MFL-11); they are not silently reinterpreted. Culture-independent tokens, entity IDs and projection/recording purity remain enforced now. See the adoption scope review for phase-entry checks.
**PRS-11 [next P4]** Localization plumbing supports incremental catalogs, explicit culture, validated templates, missing-key reporting and English fallback for unavailable translations. Card names and rules text come from the content catalog; app narration and platform chrome use their respective text domains. Existing English-only engine prompts remain usable as fallback. Broad migration of engine prompts/options to localizable keys requires separately specified data batches; full language or card-set coverage does not block the plumbing or the polish milestone. Exact locales and translation order remain content decisions under D3.

Five text domains and owners (unchanged from the earlier draft): card data text (content catalog); engine prompts and option labels (engine data plus catalog); game narration and action labels (application catalog); platform chrome (Windows resources); diagnostics (culture-invariant, English acceptable).

D3's initial selection is app-wide `en`/`es`, using a supported system language or English initially. Regional OS cultures may map to the base language; no regional catalog/override is included. Missing Spanish entries resolve to required English templates. Initial engine prompt/option migration covers the released C1 content batch and shared dependencies; other prompts keep their English fallback.

Localization is principally client presentation: App resolves semantic IDs/keys and typed arguments to viewer-safe local text. Engine gameplay and future gameplay protocol messages remain independent of selected language; two players' differing selections do not affect state, RNG, legality, action IDs, tokens or recordings. Engine may retain English diagnostic/legacy fallback text during migration, but does not render according to a player's selected culture. Semantic engine prompt data must not introduce a dependency on Presentation. Canonical names still used by rules are not translated in place; display text and gameplay identity are separated under D4. Future networking is not authorized by this boundary statement.

The user explicitly deferred the small legacy A1 Spanish audit and delegated C1 Spanish coverage on 2026-11-18. Content inventory and named translation/glossary review occur at C1 integration; they do not block P0 or catalog/resolver plumbing. English fill-ins receive no completed-Spanish-coverage credit.

## 6. Events, history, announcements

**PRS-12 [next P1b]** `PresentedEvent` has a stable identity (the engine event sequence within the session), a `MessageRef`, a category and severity, and the revision it appeared in.
**PRS-13 [next P5]** Announcement intent stays separate from history if later implemented; the announcement/UI Automation adapter and screen-reader acceptance are deferred by D20, not mandatory P5 or first-slice work. Retain this ID for historical coverage without implying implementation.
**PRS-14 [now]** History is explanatory; current state comes from the snapshot.

`PresentedEvent.EventSequence` copies `GameEvent.Seq` (zero-based), scoped to the owning match/viewer history; text never contributes to identity. Category/severity are semantic values. P1b used a local controller publication counter; P2a's publication slice now records the session revision of the publication in which an event first appears. Existing history rows/cues retain rendered English while exposing message references; redacted events build messages only from the viewer-visible update. Message/publication JSON is for tests/diagnostics, not a new persistence format.

## 7. Hidden information across surfaces

**PRS-15 [now]** Hidden identity, deck order, private hand contents and unrevealed choices appear on no player-facing surface: controls, accessible names and descriptions, tooltips, history, announcements, clipboard, redacted presentation export, player-visible diagnostics. Intentionally unredacted executable match files (MFL-2) and explicit privileged diagnostics (SES-24) are separate capabilities, not redacted player exports.
**PRS-16 [gated D21]** Hot-seat hand-off clears the previous viewer's presentation, inspector, previews and pending image completions **before** the next viewer's private state is rendered.

Gated 2026-12-10: the cross-platform client seats one person against the AI, so it has no hand-off to clear. The WinForms client that had one was retired on 2026-12-09 and its check went with it. PRS-16 returns to a current obligation, with a client test, when D21 (hot-seat) is accepted.

## 8. Serialization

Presentation models are serializable for tests and diagnostics. That is not a save format. If presentation is ever persisted it needs its own version and redaction policy **[gated]**.

## 9. Projection failure

**PRS-17 [next P2a]** A failure returns a typed projection failure with correlation data and publishes nothing partial (SES-18).

P2a implementation: history/cursors and the complete model are staged together. Projection failures carry a safe `OperationOutcome` and correlation ID; a same-viewer last-good snapshot may be shown only with `IsStale` and input blocked. A new viewer never receives the preceding viewer's fallback model. Explicit recovery reads and projects fresh state before clearing staleness. `IsReadOnly` marks session-fault inspection, and the UI does not present its outcome as a verified win/loss. These model flags and messages are presentation metadata, not engine rules or persistence identity.

## 10. Required tests

Leakage tests across every player-facing surface including accessible names and clipboard. Same snapshot and viewer give equal presentation. `PocketEngine.Presentation` has no engine or Windows reference (project-reference check). Hand-off clears prior data. L0: every `MessageRef` key has an English template and arguments match; culture change leaves state, tokens and recordings unchanged. P4 verifies catalogs, English fallback and pseudo-localized layout independently of translation completeness; translation-specific checks follow the relevant content batch.

## 11. Open items

Presentation model granularity beyond the examples (avoid one DTO per engine class). The L0 resolver lives in App, because history, refusal and announcement semantics must be consistent across clients and testable without a window; rendered language may differ per client. Windows chrome stays in client resources. C1's exact card inventory, glossary and individual reviewer remain content-integration tasks; later language batch order is deferred until the first Spanish C1 review. Whether artwork varies by language remains D15, deferred.
