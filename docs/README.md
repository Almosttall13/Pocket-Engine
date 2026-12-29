# Documentation index

Pocket Engine is a headless, data-driven rules engine with a cross-platform client (Windows, Linux and Android). Start with the [project README](../README.md) for build and test commands. The shipped rulesets are `pocket-v1` through `pocket-v4`; the client requires v4 Energy Preview.

The [cross-platform client roadmap and A0–A5 success criteria](client/roadmap/cross-platform-client-roadmap.md) and [decision register](client/architecture/decision-register.md) govern the Avalonia migration. A0–A4 are Done, including real-engine Windows/Android turns, functional lifecycle and input/resource checks. A5 is Started; [current measurements](../clients/a5-evidence.json) distinguish device results from open startup, Windows VM, CI and owner-acceptance gates. The WinForms client was retired on 2026-12-09; the [Windows roadmap](client/roadmap/windows-client-roadmap.md) retains its history, and portable contracts remain in force.

## Overview

- [Architecture](overview/architecture.md)
- [Pokémon TCG Pocket Ruleset](overview/game-rules.md)

## Engine contracts

- [Agents, the action boundary and replay](engine/agents-and-replay.md)
- [Composition matrix: what a read of an earlier result sees](engine/composition-matrix.md)
- [Continuations: how the engine pauses and resumes](engine/continuations.md)
- [The effect contract: adding a new primitive](engine/effect-contract.md)
- [Hardening of the continuation architecture](engine/hardening.md)
- [Mutation testing](engine/mutation-testing.md)
- [The refusal contract](engine/refusal-contract.md)
- [Save format (schema v4)](engine/save-format.md)

## Card authoring, schemas and coverage

- [Write your first card](cards/authoring-start.md)
- [Authoring Cards & Effects: A Practical Guide](cards/authoring-cards-and-effects.md)
- [C2 rumor readiness note](cards/coverage/c2-rumor-readiness.md)
- [C2 Legend of the Silver Ocean release audit and plan](cards/coverage/c2-release-audit.md)
- [Card-pool survey: which real cards hit the open composition gaps](cards/coverage/card-pool-survey.md)
- [Set Coverage - Round 3: audit of A3a and B3a](cards/coverage/set-coverage-round3.md)
- [Trainer Coverage - Round 4: every Item, Supporter, Tool and Stadium](cards/coverage/trainer-coverage-plan.md)
- [Review-Needed card coverage plan](cards/review-needed-coverage-plan.md)
- [Reviewing cards](cards/reviewing-cards.md)
- [Coin Flip Effect Schema](cards/schemas/coin-flip-schema.md)
- [Damage Modifier Effect Schema](cards/schemas/damage-modifier-schema.md)
- [Denial: "can't" effects](cards/schemas/denial-schema.md)
- [Energy Manipulation Effect Schema](cards/schemas/energy-manipulation-schema.md)
- [Information, board and borrowed-attack effects (new-cards ledger)](cards/schemas/information-and-board-effects.md)
- [Conditions, Reactions and Tools](cards/schemas/reaction-schema.md)
- [Targeting schema (Revision 2) - what changed in the engine](cards/schemas/targeting-migration.md)
- [Targeting Schema (Revision 2)](cards/schemas/targeting-schema.md)
- [Unsupported composition patterns (the register)](cards/unsupported-patterns.md)

## Client architecture

- [Client Architecture Changes](client/architecture/CHANGES.md)
- [Client audit, December 2026](client/architecture/client-audit-2026-12.md)
- [Scene state machine (Milestone 4 B2)](client/architecture/scene-state-machine.md)
- [Input and intents (Milestone 4 B3)](client/architecture/input-and-intents.md)
- [Layout rules and size classes (Milestone 5 L0)](client/architecture/layout-rules.md)
- [Gameplay gaps (Milestone 6 G0)](client/architecture/gameplay-gaps.md)
- [Motion plan (Milestone 7 A1)](client/architecture/motion-plan.md)
- [Phase 2b adoption-exception review](client/architecture/phase2b-adoption-review.md)
- [Phase 2a exit review](client/architecture/phase2a-exit-review.md)
- [Phase 3 exit review](client/architecture/phase3-exit-review.md)
- [Post-Phase 2b release checklist review](client/architecture/post-phase2b-release-review.md)
- [1. Application Architecture and Dependency Contract](client/architecture/contracts/01-application-architecture.md)
- [2. Engine–Client Offers and Responses Contract](client/architecture/contracts/02-engine-client-offers.md)
- [3. Session, Publication and Fault Contract](client/architecture/contracts/03-session-publication-faults.md)
- [4. Interaction Contract](client/architecture/contracts/04-interaction.md)
- [5. Presentation and Localization Contract](client/architecture/contracts/05-presentation-localization.md)
- [6. Image Ownership Contract](client/architecture/contracts/06-image-ownership.md)
- [7. Match File and Compatibility Contract](client/architecture/contracts/07-match-files.md)
- [8. Application Lifecycle and Diagnostics Contract](client/architecture/contracts/08-lifecycle-diagnostics.md)
- [Decision Register (Third Draft)](client/architecture/decision-register.md)
- [D16 cancellable-agent spike](client/architecture/d16-cancellable-agent-spike.md)
- [Phase 2b bounded shutdown and timing follow-up](client/architecture/phase2b-bounded-shutdown.md)
- [D18 journal-first fault-capture spike](client/architecture/d18-fault-capture-spike.md)
- [Interim close-latency spike](client/architecture/close-latency-spike.md)
- [Image-memory accounting](client/architecture/image-memory-accounting.md)
- [Phase 0 Windows reference-test package (retired)](client/architecture/reference-test-package.md)
- [Manual Checks (template)](client/architecture/manual-checks.md)
- [Phase 0 performance baselines](client/architecture/performance-baselines.md)
- [Review Status: First-Draft Findings Against the Code](client/architecture/review-status.md)
- [Verification Exceptions](client/architecture/verification-exceptions.md)
- [Verification: Requirement IDs and the Check That Enforces Them](client/architecture/verification.md)
- [Client match files](client/client-match-files.md)
- [Windows Playable Client (retired)](client/playable-client-guide.md)
- [Milestone 4: client foundations](client/roadmap/milestone-4-client-foundations.md)
- [Milestone 5: responsive layout](client/roadmap/milestone-5-responsive-layout.md)
- [Milestone 6: gameplay completeness](client/roadmap/milestone-6-gameplay-completeness.md)
- [Milestone 7: card animation](client/roadmap/milestone-7-card-animation.md)
- [Milestone 7: how the animations should look](client/roadmap/milestone-7-animation-spec.md)
- [Milestone 8: deck builder and match setup](client/roadmap/milestone-8-deck-builder.md)
- [Milestone 9: energy effects and motion everywhere](client/roadmap/milestone-9-energy-effects-and-motion.md)
- [Milestone 10: a stronger computer opponent](client/roadmap/milestone-10-stronger-opponent.md)
- [Milestone 11: LAN play](client/roadmap/milestone-11-lan-play.md)
- [Pocket Engine — Windows Client Roadmap (Third Draft)](client/roadmap/windows-client-roadmap.md)

## Simulation

- [Simulation baselines and measurement protocol](simulation/simulation-baselines.md)
- [Phase 2a confirmation: heuristic priors and heuristic choice answers](simulation/simulation-confirmation-2a.md)
- [Simulation Platform and AI Roadmap](simulation/simulation-platform-roadmap.md)
- [The simulation platform](simulation/simulation-platform.md)

## Earlier roadmaps and design notes

- [D5 design note: a Trainer-level play condition](d5-trainer-play-condition-design.md)
- [Effect descriptors: where per-primitive facts live, and where they should converge](effect-descriptor-direction.md)
- [Playable Client: Reusable Battlefield Milestone](playable-client-battlefield-roadmap.md)
- [Playable Client Battlefield UX Follow-up](playable-client-battlefield-ux-roadmap.md)
- [Playable Client Roadmap](playable-client-roadmap.md)
- [Playable Client Stabilization](playable-client-stabilization-roadmap.md)
