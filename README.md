# Pocket Engine

A headless, data-driven Pokémon TCG Pocket rules engine implemented in C# on .NET 8.

The engine separates card data from rules execution: card and ruleset definitions live in JSON, while the engine provides the state model, action validation, effect resolution, event system, deterministic randomness, and player decision flow needed to execute games.


## Requirements

- .NET 8 SDK. On Debian/Ubuntu without the official Microsoft apt feed configured, `sudo apt install dotnet-sdk-8.0` works from the standard Ubuntu repositories.

## Quick start

Build the portable solution: `dotnet build PocketEngine.sln`
Run the CLI demo games: `dotnet run --project src/PocketEngine.Cli`
Run the test suite: `dotnet run --project src/PocketEngine.Tests`

Play a game yourself against the AI: `dotnet run --project src/PocketEngine.Cli -- play` (see "Playing against the AI" below).

The CLI uses randomized seeds by default and prints the seed used for each run. Pass `--seed <n>` to reproduce a deterministic run.

See the [documentation index](docs/README.md) for the organized guides and [current Windows/Android client roadmap and phase success criteria](docs/client/roadmap/cross-platform-client-roadmap.md). The [Windows roadmap](docs/client/roadmap/windows-client-roadmap.md) retains legacy implementation history.

## Cross-platform client migration

The approved next client targets Windows and Android with Avalonia/SkiaSharp and pocket-v4 Energy Preview. See [the migration roadmap](docs/client/roadmap/cross-platform-client-roadmap.md) and [bootstrap instructions](clients/README.md). Bootstrap is not first-playable acceptance; the legacy commands below remain available until the owner's retirement gate passes.

The repository holds two independent builds:

| Folder | SDK | Packages | Entry point |
| --- | --- | --- | --- |
| repository root (`src/`, `tools/`) | .NET 8 (`global.json`) | none; `NuGet.Config` clears every source | `PocketEngine.sln` |
| `clients/` | .NET 10 (`clients/global.json`) | Avalonia 12.2.1 from nuget.org (`clients/NuGet.Config`) | `clients/PocketEngine.Clients.slnx` |

Engine, CLI, simulation and test work never needs the .NET 10 SDK, the Android workload or network access. The APP-12 architecture test keeps it that way: it fails if a project under `src/` or `tools/` takes a package, targets anything but .NET 8, or references `clients/`. The `client-acceptance` workflow runs only when files the clients build from change.

## Windows playable client

Run `dotnet run --project src/PocketEngine.Client` from the checkout with the .NET 8 SDK and Windows Desktop targeting pack. Select **Heuristic AI**, **MCTS AI**, or **Two humans**. In hot-seat play, pass the device and select **Ready** to reveal the next seat's view.

The visual battlefield shows Active and Bench Pokémon, HP, attached Energy, conditions, and points. The artwork hand supports keyboard navigation and drag-and-drop for offered board actions. Select a card to see its actions and eligible targets. The engine supplies legal actions and pending choices. Use **Card details** (F6) and **History** (F7) to inspect cards and review events. The bundled art manifest covers the shipped decks, with fallback tiles for other cards.

Use **Save game** to write a `.pocketmatch` file at a decision boundary. **Resume match** restores that decision, and **Open replay** shows the recording on the visual battlefield with step, play/pause, and restart controls. Match files can reconstruct both seats, so keep them private during play.

Run the Windows workflow suite with `dotnet run -c Release --project src/PocketEngine.Client.Tests`. Append `-- --battlefield-profile` to measure artwork loading, responsiveness, and resource usage.

See the [Windows client guide](docs/client/playable-client-guide.md), [match file compatibility](docs/client/client-match-files.md), [playable client roadmap](docs/playable-client-roadmap.md), [stabilization roadmap](docs/playable-client-stabilization-roadmap.md), [battlefield roadmap](docs/playable-client-battlefield-roadmap.md), and [battlefield UX roadmap](docs/playable-client-battlefield-ux-roadmap.md).

See the [simulation platform roadmap](docs/simulation/simulation-platform-roadmap.md), [simulation guide](docs/simulation/simulation-platform.md), and [arena baselines](docs/simulation/simulation-baselines.md) for tournament tooling.

See the [Review-Needed coverage plan](docs/cards/review-needed-coverage-plan.md) for cards in the review queue and the [trainer coverage plan](docs/cards/coverage/trainer-coverage-plan.md) for the broader Trainer work.

## A note on NuGet

The Avalonia projects under clients/ use their own SDK pin and NuGet.Config for the approved graphics packages. The root offline policy below remains for the portable solution; it is not a claim that the new UI has no packages.

The portable engine/tool solution intentionally has **zero third-party package dependencies** - `System.Text.Json` ships with the .NET runtime. The root `NuGet.Config` pins an empty package source list (`<clear />`) so `dotnet build`/`dotnet run` never try to contact `nuget.org`. This matters if you're building in a network-restricted environment (e.g. a sandbox or CI runner with an allow-list of domains) where `api.nuget.org` isn't reachable - the build simply never asks for anything from it.

One consequence: `src/PocketEngine.Tests` is **not** an xUnit/NUnit/MSTest project. It's a small (~220-line) hand-rolled runner (`TestRunner.cs`) that gives the same "list of named tests, pass/fail summary, non-zero exit on failure" contract the original `npm test` (Node's built-in test runner) had - built that way specifically so the whole solution restores and builds with no package feed at all. If your environment does have NuGet access, swapping `PocketEngine.Tests` for a real xUnit project is a mechanical change: add
the `Microsoft.NET.Test.Sdk`, `xunit`, and `xunit.runner.visualstudio` package references, rename `Test(...)` calls to `[Fact]`-attributed methods, and replace the `Assert` helper class with `Xunit.Assert`. The test *bodies* themselves don't need to change.

## Design goals

Pocket Engine is designed around a few core principles:
- **Headless core** --- game rules do not depend on a UI, console, network transport, or AI implementation.
- **Data-driven cards** --- card behavior is represented by JSON effect data wherever practical rather than card-specific C# logic.
- **Single rules boundary** --- applications submit actions to the engine; the engine determines legality and applies the resulting state changes.
- **Composable effects** --- reusable effect primitives express damage, status, energy movement, searches, choices, conditions, modifiers, and other card behavior.
- **Explicit player decisions** --- when an effect requires a player decision, resolution can pause and later resume without the card or client needing to know how suspension works.
- **Deterministic randomness** --- seeded randomness makes shuffles, coin flips, and other random operations reproducible.
- **Observable execution** --- game events provide a structured record of what happened, while the CLI turns those events into human-readable logs.
- **Extensible schema** --- the JSON representation is intentionally flexible enough to support evolving card mechanics without requiring a new C# type for every effect shape.

## Architecture

The core execution model is:

``` 
1. PlayerAction is decided
2. RulesEngine will…
	A. validate legality
	B. resolve effects
		* EffectResult
		* PendingChoice
		* State changes
	C. StateTransition / GameState
3. GameEvent stream
```

Applications such as the CLI and AI interact with the same action boundary (`PerformAction` throws a `RuleViolation` for a refused action; `TryPerformAction` returns the refusal instead; both, and recording and replaying games, and the search player, are in `docs/engine/agents-and-replay.md`):

``` 
1. Application
2. PlayerAction
3. RulesEngine.PerformAction(...)
4. GameState + Events
```

The application decides what it wants to do; the engine decides whether that action is legal and what it does.

## Project layout

```
PocketEngine.sln
global.json              pins the .NET SDK (8.0.x, rolls forward to a newer feature band)
Directory.Build.props    shared build settings: warnings are errors, analyzers on, nullable on
NuGet.Config
.gitattributes           LF line endings for everything pinned or compared byte for byte
.github/workflows/ci.yml the CI jobs, in tiers: fast on PRs (Linux), full on merges to main (Linux and Windows), a nightly sweep; label a PR full-ci for the full run

data/
  cards/                 one file per card, named <set>-<number>-<kind>-<name>.json (kind: p Pokemon, i Item, s Supporter, ...); the id inside matches the file name
    a0_promo/  a1_genetic_apex/  a1a_mystical_island/  a2_space-time_smackdown/  a2a_triumphant_light/  a2b_shining_revelry/
    a3_celestial_guardians/  a3a_interdimensional_crisis/  a3b_eevee_grove/  a4_wisdom_of_sea_and_sky/  a4a_secluded_springs/  a4b/  b4b/
    b/  c1_dual_fusion/  pc_promo_c/  released cards, loaded by default
    review-needed/       cards that load but whose text or numbers still need a human check (loaded only on request)
    work-in-progress/    cards that depend on something not built yet (loaded only on request)
  review-ledger.json     who reviewed each released card, and at which content hash (the gate: ReviewLedgerTests; see docs/cards/reviewing-cards.md)
  reference/cards.json   the trimmed public dataset the review checks compare cards with (rebuilt by `ReviewCards fetch`)
  cards-desugared/       every card, flat by file name, with canonical targets; GENERATED by tools/DesugarCards from data/cards (CI fails if it is stale)
  decks/                 *.json deck lists
  rulesets/pocket-v1.json, pocket-v2.json, pocket-v3.json, pocket-v4.json (v3 plus the Energy Preview)  every rule in the file is either played by the engine or refused at load by Ruleset.Validate; an unknown key is an error

schemas/card.schema.json  JSON Schema (draft 2020-12) for a card set file; generated from the registry and the effect classes (POCKET_UPDATE_SCHEMA=1), checked against every card file by CardSchemaTests
docs/                    the rules (Game-Rules.md) and the contracts: architecture.md, effect-contract.md, refusal-contract.md, save-format.md,
                         continuations.md, hardening.md, targeting-schema.md (and targeting-migration.md), authoring-cards-and-effects.md,
                         agents-and-replay.md (the action boundary, `TryPerformAction`, the action JSON format, recording and replay, agents), card-pool-survey.md, reviewing-cards.md (the review ledger and the `ReviewCards` tool), information-and-board-effects.md, and one schema per effect family (damage-modifier-schema.md,
                         energy-manipulation-schema.md, coin-flip-schema.md, denial-schema.md, reaction-schema.md, unsupported-patterns.md: what an effect list cannot express, composition-matrix.md: what every read of an earlier result sees, generated and run by CompositionMatrixTests, effect-descriptor-direction.md: how per-primitive facts are kept and where they should converge, set-coverage-round3.md: what the engine can and cannot write for the A3a and B3a cards, gap by gap). DocsTests checks the facts
                         these pages repeat from the code (the pause table, the save version, the parts table)

src/
  PocketEngine/          the engine (no UI, no I/O beyond loading files)
    Actions/             PlayerAction, ChoiceData / ChoiceResolver / PendingChoice, IActionGenerator, StateTransition
    Ai/                  IAgent (what a player's decision-maker implements), HeuristicAgent (a fixed priority list), UniformRandomAgent (uniform over the legal actions, for fuzzing), ExternalAgent (answers come from a UI or the network), IAsyncAgent and GameDriver (the one loop that plays a game with any agents; strict), Mcts/ (MctsAgent, a search player; MctsArena, which measures one agent against another; see docs/engine/agents-and-replay.md)
    Continuations/       plain-data frames: what is pending, as data (JSON round-trip)
    Effects/             EffectToolkit (public helpers for every primitive), EffectRunner, ConditionEvaluator, the primitive families
                         (Damage, Energy, Cards, Pokemon, Standing, Flow, Attack, Information, Intercept), Registries (one set per CardDatabase), Modifiers, Denials, Reactions, TargetSelector
    Engine/              RulesEngine (the facade, partial across RulesEngine.*.cs), EngineContext (composition root), Ports, Legality, ActionGenerator,
                         AttackResolver, TrainerResolver, AbilityResolver, KnockoutResolver, TurnManager, GameEndResolver, ChoiceManager, GameInvariants, SaveGame
    Events/              EventBus, GameEvents (typed), EventRedaction
    Model/               CardDatabase, CardDefinition (init-only), CardInstance, CardRef, GameState, GameView, Ruleset, the schema enums
    Targeting/           target specs, parser, validator, writer, desugarer
    Util/                IRandomProvider, Rng
  PocketEngine.Cli/      console demo: plays full games with GameDriver and prints the event log
  PocketEngine.App/      local session host and viewer-scoped presentation projection
  PocketEngine.Client/   Windows desktop client for local play and replay
  PocketEngine.Client.Tests/ Windows client workflows and performance profile
  PocketEngine.Tests/    the hand-rolled runner (TestRunner.cs: --filter / --skip / --list / --times), fixtures (Fixtures.cs, TestData.cs, GoldenFiles.cs).
                         A test file is a static class named `...Tests` with `All()` returning `(name, body)` pairs (or `RegisterAll()`); the runner finds every
                         such class by reflection, shows its tests as `[group] name` (the group is the class name in kebab case), and fails if a `...Tests` class offers none
                         and one file per area; golden/ holds the pinned event log and refusal log

tools/
  ci.sh                  the CI gate: build (warnings are errors), tests, invariant sweep, desugared-data check (POCKET_CI_TIER: full, fast, docs)
  ReviewCards/           the review tool: sheet, check, promote, accept, baseline, fetch (docs/cards/reviewing-cards.md)
  survey/                survey.py: how much of the card pool the engine can express (docs/cards/coverage/card-pool-survey.md)
  DesugarCards/          rewrites card files with canonical targets: dotnet run --project tools/DesugarCards -- data/cards data/cards-desugared
  Mutate/                mutation testing with no packages: breaks a source file one small way at a time and reports the faults no test noticed (docs/engine/mutation-testing.md)
```

## Testing

The test project uses a small dependency-free test runner so the solution can build without external package dependencies.

Tests cover the rules and engine behavior, including areas such as:

- action legality
- state transitions
- effect results and scope
- weakness and damage calculations
- status mechanics
- choices and pausable resolution
- deterministic randomness
- replay/determinism behavior
- deck and setup validation, and the global state invariants (random real-deck games run with `VerifyInvariants`)

**Parity pins** (what restructuring the engine must not change): `golden/event-log.txt` is the full event log of 24 seeded real games; `golden/refusal-log.txt` is the code and message of every refusal those games' hostile and exhaustive probe actions get; `ExtractionParityTests` pins event order for multi-step situations (recoil, Checkup, promotion), admission while paused or finished, and pause / save / load / resume. A golden that is **missing fails** - it is never written by a plain run - and a mismatch names the first line that differs. An intended change regenerates the goldens with `POCKET_UPDATE_GOLDEN=1`; then review the diff.

Games in the tests are played by `GameDriver`, which is strict: an action an agent chose from the legal list that the engine refuses is a failure (a disagreement between the generator and admission), never skipped.

Run: `dotnet run -c Release --project src/PocketEngine.Tests`

Useful options (after `--`, or the environment variable in brackets): `--filter TEXT` runs only tests whose name contains TEXT (repeatable; `re:PATTERN` for a regex) [`POCKET_TEST_FILTER`]; `--skip TEXT`; `--list` prints the names and stops; `--times` prints the slowest tests; `--no-trace` hides stack traces. A failure shows its stack and, for strings, where the two texts first differ. The real card database is loaded once per run (`TestData`); a test that edits cards loads its own copy.

Adding an effect primitive: see `docs/engine/effect-contract.md`. Authoring cards: `docs/cards/authoring-cards-and-effects.md`. Releasing a card (review sheet, ledger, promote): `docs/cards/reviewing-cards.md`.

## CLI and observability

The CLI produces detailed event-based logs with resolved card and Pokémon names.

Logs include events such as:

- setup and board placement
- draws
- card plays
- evolution
- Energy attachment and discard
- attacks
- damage and healing
- coin flips
- status changes
- searches
- choices and promotions
- knockouts
- score changes
- game completion

A deterministic seed makes a log reproducible, which makes the CLI useful as a lightweight integration and debugging surface.

## Playing against the AI

```
dotnet run --project src/PocketEngine.Cli -- play [--deck <id|path>] [--opponent <id|path>] [--name <name>] [--seed <n>] [--no-color]
dotnet run --project src/PocketEngine.Cli -- play --list-decks
```

The CLI plays `pocket-v2` (`pocket-v1` plus a 30-turn limit - a game nobody has won by then is a draw - a 10-card hand limit (`hand`) and rentals going back to the deck (`rental`); see `docs/overview/game-rules.md`). You pick a deck (or pass `--deck`), place your opening Pokémon, then take turns against the AI (`HeuristicAgent`). Each turn you get a numbered menu of exactly the actions
`GenerateLegalActions` returns (play to the Bench, evolve, attach Energy, Trainers, Abilities, Retreat, Attack, End turn); attacks you cannot use yet are listed with the engine's
own reason (`WouldAdmit`). Choices raised by effects (targets, Energy division, attack to copy, ...) are asked as they come up. Anywhere you can type `b` (board), `h` (hand with
card text), `i <ref>` (card info: `A`, `B1`, `OA`, `OB1`, `H1`...), `d` (discards), `?` (help) or `q` (concede).

The CLI is an application in the sense of the architecture above: it contains no rules. You see `ViewFor(you)` and a log projected for you, so the AI's hand, deck and
unrevealed opening board stay hidden. The same seed and the same answers replay the same game. `PocketEngine.Tests` plays whole scripted games through it (`CliPlayTests.cs`),
including random decks drawn from every released card.

Two small engine additions came with it, both read-only: `RulesEngine.MaxHpInPlay` (maximum HP with Stadium/Tool bonuses applied) and `Candidates` / `Cardinality` on
`PendingChoiceView` (what a client needs to answer a `select` / `distribute` choice).

## Current development direction

The engine is being developed incrementally around a stable headless core with the intent on evolving Pocket Engine into a deterministic, data-driven rules engine where cards are composed from reusable mechanics, and other applications interact with the engine without containing game logic.

### Milestone 1 --- Action/state boundary

Milestone Goal: Establish the core interface creates the foundation to allow for future mechanics — and eventually the UI, AI, LAN, and replay systems.

Status: Completed.

The engine established a consistent action pipeline:

```
PlayerAction
	* RulesEngine
	* StateTransition
	* GameState
```

Legal-action generation and direct action execution share the legality rules.

### Milestone 2 --- Pausable resolution

Milestone Goal: Allow the rules engine to pause while waiting for a player decision, preserve all necessary resolution state, and resume deterministically when the decision is supplied.

Status: Completed for the current supported scope.

The engine established:

```
PlayerAction
	* resolve effects
	* PendingChoice
	* pause
	* ChoiceResponse
	* resume
	* StateTransition
```

Promotion, forced switching, manual search, and other supported player decisions use the generic choice path rather than separate pending-action mechanisms.

Architecture: the three principles, the parts, and who owns each state transition (enforced by the `ownership` tests) are in `docs/overview/architecture.md`.

Pending work is held as plain-data frames on `GameState.Continuations` (see `docs/engine/continuations.md`), not closures, so a paused game's remaining work is part of its state. `RulesEngine.Save()` / `Load(json)` write and read that state - with the RNG position and the per-game card-id counter - so a game can be saved and resumed at any point, including while a choice is pending. Effect primitives that can pause follow the pause contract in `docs/engine/effect-contract.md`.

**Validation and invariants.** `StartGame` (which returns nothing; read the table with `ViewFor(playerId)`) refuses (with a `RuleViolation` whose `Details` lists every problem) anything but two players with distinct ids and legal decks: 20 cards, at most 2 copies per card *name*, at least one Basic Pokémon, only known Pokémon/Trainer cards, 1-10 (the ruleset's `deckEnergyTypesMin` / `deckEnergyTypesMax`) known, distinct, lower-case Energy types. `DeckRules.Relaxed` skips only the size / copies / Basic checks, for tests with synthetic decks. `SetupPlacement` is all-or-nothing: one submission per player, one Active (a Basic from the hand), 0-BenchSize Basics on the Bench, no repeats - anything else is rejected, never truncated - and play starts only when both players are ready. `GameInvariants.Check` is a pure checker of the whole `GameState` (each card exactly once and with its owner, zone limits, Energy/status vocabulary, consistent pending-choice state, ...). Set `RulesEngine.VerifyInvariants = true` (the CLI and every test engine does) to run it after `StartGame`, after every action - refused ones too, which must leave state unchanged - and after `Load`; a failure throws `InvariantViolation` naming every problem. `CheckInvariants()` is always available. Tests that hand-build a board call `RebaselineInvariants()` so the card-count history restarts from it.

Nested choices remain outside the current continuation scope.

### Milestone 3 --- Composable effect resolution

Status: Completed for the current supported scope. Targeting is a single pipeline for how effects say what they act on
(candidate generation, selection, choices, result references, hidden information, load-time validation); see
`docs/cards/schemas/targeting-schema.md`. The composition contract (what an effect list may and may not express) is proved by tests rather
than by prose: see `docs/cards/unsupported-patterns.md` (everything refused or not modeled, one row each), `docs/engine/composition-matrix.md`
(what every read of an earlier result sees in every situation) and section 6a of `docs/cards/authoring-cards-and-effects.md`
(the contract in one place).

**Scope.** Milestone 3 delivers composable effect resolution within the existing pause/resume boundary: effects, conditions,
targets, choices, intermediate results, references between results, and sequential and conditional execution. Nested
continuation (a player choice inside a coin-flip branch, a `Reaction`'s `then`, or one remembered across turns) is **not** part
of this milestone; it is a separate concern and is recorded as unsupported.

**Exit criteria.** All ten hold (checked 2026-11-08; 1,494 tests, Windows and Ubuntu):

1. [x] **Release gate is green.** `tools/ci.sh` passes on Linux and Windows with `# fail 0`; a nightly sweep (5,000 games, fresh seed) passes; the wider hidden-information sweep (`POCKET_NI_GAMES=150 POCKET_NI_STRIDE=1`) passes.
2. [x] **Parity is preserved.** `golden/event-log.txt` and `golden/refusal-log.txt` are byte-identical to the baseline taken before this work. Any new golden is a separate file whose diff a person reviewed.
3. [x] **Every unsupported composition pattern is registered.** The unsupported-patterns register lists each pattern with an ID, why it is unsupported, and the load-time error that refuses it (or, for a runtime backstop, why a load-time check is not possible). No row lacks either a load-time answer or a proving test.
4. [x] **Composition coverage is mechanical.** The composition matrix test passes: every producer, read site and situation is tested, rejected at load (naming a register row), or marked not applicable with a reason; a new primitive without cells fails the build.
5. [x] **Result references behave the same across pauses, save/load, and stale or skipped producers**, and the resulting semantics (empty / 0 / false, never a fault) are written in the authoring guide.
6. [x] **The two Energy distribution implementations (`AttachEnergy`, `MoveEnergy`) agree, or differ on purpose** and say so in `docs/cards/schemas/energy-manipulation-schema.md`.
7. [x] **No accepted-but-ignored fields on composition primitives.** `AttachEnergy`, `MoveEnergy`, `EnergyDiscard`, `FlipCoins`, `Switch`, `Search`, `SearchRandom` and `VariableDamage` are covered by the field audit (`EffectFields`).
8. [x] **Docs match the code.** `DocsTests` passes, and no schema page states something the register or the code contradicts.
9. [x] **The authoring guide carries the final composition contract.**
10. [x] **This section is updated to "Completed"** in its own final commit (this change).

Not part of this milestone: the unified effect-descriptor refactor (direction A chosen; steps in `docs/effect-descriptor-direction.md`),
further reduction of duplicated primitive metadata, nested continuation, and the Professor Sada effect (U13).

Decisions already made: `MoveEnergy` supports `distribution: "playerChoice"` only; nested continuation is out of scope.
"Attach N different types of Energy" (Professor Sada) is wanted by a real card and is tracked in the register as U13; it is a known gap that is
built after this milestone closes, once the hazard it exposed (U14) is refused at load.

## Architectural boundary

The central rule for future work is:

> **Cards describe what should happen. The engine determines how it
> happens. Applications decide what to ask for and when to submit
> actions.**

In particular:

- card data should not contain UI, CLI, AI, or networking behavior
- effect implementations should not contain client-specific decision logic
- clients should not reimplement rules or legality checks
- suspension and continuation should remain resolution-runtime concerns
- reusable engine primitives should be preferred over card-specific special cases

This keeps the rules engine usable as the common core for future
clients, AI, replay, and networked play.

## Hardening and CI

See `docs/engine/hardening.md` (refusal audit, card register, scenarios, load-time pause analysis, CI gate) and `docs/engine/save-format.md`. Run `tools/ci.sh` for the full gate.
