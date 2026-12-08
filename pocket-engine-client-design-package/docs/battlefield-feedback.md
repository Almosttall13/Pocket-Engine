# Battlefield feedback: draft Engine handoff

Updated 2026-12-03. Proposal for Engine/App review, not an instruction to change engine code yet. Expanded feedback is later work and is not a first-playable dependency. Concede is separately in flight. The supplied Energy-preview patch already proposes its own preview event and must not be duplicated here.

## Snapshot and event contract

First playable installs complete viewer-authorized snapshots without animation. Later animation may use ordered feedback to advance a displayed snapshot to a published checkpoint; the final authorized snapshot remains authoritative. Missing/unknown events must fall back to that snapshot under the shared input gate rather than leave a partial state playable. Feedback must describe actual resolution; never infer weakness, source, card identity or intermediate HP from the final board or localized history text.

Existing engine events remain semantic game facts with deterministic ordering. App supplies session/view scope, publication revision and cursor range in its projection. Do not add UI widget IDs, durations, screen coordinates, colors or translated sentences to the engine log. Keep engine event sequence numbers stable identifiers for deduplication; checkpoint boundaries must identify which publication includes which events. Reject feedback from a retired viewer/session before storing or drawing it.

## Proposed event information

Names below describe requirements, not final API declarations. Prefer backward-compatible enrichment or additive events after reviewing existing recording/golden consumers.

| Semantic fact | Present starting point | Required information for later feedback / gap to review |
| --- | --- | --- |
| Attack declaration | `AttackDeclared`, `AttackCopied`, later reveal events | Acting player, attacker instance and displayed definition, actual attack identity/source, and identities newly revealed at their actual reveal event. Do not move a later reveal earlier into declaration |
| HP change | `DamageApplied`, `DamageHealed`, `DamageMoved`, `DamageIntercepted` | Affected instance/visible definition, HP and effective maximum before/after, resolved amount, stable reason/category and authorized source. Distinguish attack, weakness contribution, condition, recoil, prevention and movement; do not label all damage from a final total as weakness |
| Knockout / alternate destination | `PokemonKnockedOut`, `PokemonDiscarded`, `KnockedOutToHand` | Owner, visible top-card identity, ordered cards in the departing stack and their actual destination/order. Include attached Tools and Energy disposition separately. Preserve replacement-to-hand/deck behavior; never force Tool-on-top if the engine's actual destination/order differs |
| Discard / return / shuffle | Existing zone-movement events | Ordered movement of authorized instance/definition identities, source/destination zones and public count deltas. Hidden moves retain counts/redacted identities. Review simultaneous moves and stack ordering explicitly |
| Points | `PointAwarded`, `KnockoutPointsChanged` | Scoring seat, points before/after, awarded delta and causal event. Modified knockout worth is not itself another award |
| Markers and conditions | Status events and projected `StandingEffectView` | Stable effect/condition identity, affected player/card, add/update/remove semantics, display amount/duration and source when viewer-authorized. Localized strings are insufficient as identities; conditional effects must not be displayed as unconditional facts |
| Energy preview | Supplied patch: `EnergyPreviewUpdated`, `NextEnergyChanged`, `PlayerView.EnergyPreview` | Reuse the final integrated patch contract. Both previews are public. Presentation uses `EnergyZonePresentation.Preview`; read the published value rather than draw RNG in Scene |
| Promotion / retreat / evolution | `ActivePromoted`, `RetreatDeclared`, `PokemonEvolved` | Visible outgoing/incoming identities and ordered zone changes, plus effective HP transitions if needed. Retreat payment is part of the accepted retreat action, not assumed to be a separate required choice |
| Terminal result / concede | `GameEnded`; concession implementation in flight | Use the final outcome and conceding seat from the owning Engine work. Settle winner-versus-queued-concede and pending-choice/fault semantics there before client integration |

## Ordering, privacy and acceptance questions for Engine review

1. Define causality/cursor boundaries for one accepted action spanning several choices and for effects triggered during damage/knockout. Which event establishes the post-action snapshot checkpoint?
2. Define HP fields as effective remaining HP before and after each actual mutation, including max-HP changes, prevention and simultaneous knockouts. HP deltas are not a second rules calculation in App.
3. Define actual stack/discard order and alternate destinations from engine behavior. A reference-game screenshot is insufficient to change rules or existing deterministic ordering.
4. For every new field, specify viewer audience/redaction. Public HP/points cannot smuggle source identities or unrevealed setup cards. Card definitions may be public while the fact that an instance is in a hidden zone is private.
5. Preserve read/event projection purity, canonical gameplay identifiers, stable replay handling and existing schemas when possible. Identify save/recording/golden migration only if the selected change requires it; do not claim additive fields automatically preserve every consumer.
6. Deliver focused seeded fixtures covering attack weakness, condition damage, healing/max-HP changes, knockout stacks with Tools, alternate destinations, multi-knockout points, hidden moves and viewer changes. Compare redacted timelines against snapshot checkpoints and verify state/RNG are unaffected by reads.

Before handing implementation to the Engine team, settle concrete field types, event timing, ordering, compatibility strategy and ownership against the current engine revision. This document is the review checklist and proposed information inventory, not an accepted engine API or evidence that any new events exist.

**2026-12-04 status:** Energy Preview is merged at 8dc56f5 / PR #40; use pocket-v4 and the Presentation Preview field. Concede and expanded events are separately owned work, not verified here. Names use Gill Sans Nova Heavy, prose Book and HP/damage Futura Heavy; supplied font archives are owner-authorized for bundling. CJK is deferred. Process-loss fixture restart and the normal-art versus pressure-fallback rule are approved. First-playable scope and the asset inventory take precedence over historical statements above.
