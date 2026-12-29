# 1. Application Architecture and Dependency Contract

**Migration scope — 2026-12-04:** D19/D20 and the [cross-platform roadmap](../../roadmap/cross-platform-client-roadmap.md) govern the new Avalonia UI. Existing engine/App/Presentation authority/privacy/token invariants remain. WinForms controls, Bitmap/GDI ownership and UIA evidence below describe the legacy adapter. Apply [the packet's shared contracts](../../../../pocket-engine-client-design-package/docs/index.md) for the new renderer, platform lifecycle, exact fonts and artwork budgets; screen-reader/full-keyboard/announcement obligations are deferred without dropping cancellation, state clarity or semantic test identities.


**Status:** Approved working baseline, 2026-11-17; implementation remains phased
**Owner:** Application/client team; engine team reviews the engine boundary
**Related:** all other contracts

## 1. Purpose

Say which code lives where, which way dependencies point, and how that is checked. The aim is that the WinForms form never becomes the match orchestrator or a place where rules live, and that match logic can be tested without Windows.

## 2. Layers and assemblies

| Layer | Assembly | Owns | May reference |
|---|---|---|---|
| Rules engine | `PocketEngine` | Rules, legal actions, effects, state, events, randomness, agents | .NET only |
| Application | `PocketEngine.App` | Session, match controller, interaction model, projector, match files, content catalog facade | Engine, Presentation |
| LAN play | `PocketEngine.Lan` | The connection between two devices that play one shared match: messages, the host's end, the guest's end | App, Engine, Presentation |
| Presentation | `PocketEngine.Presentation` | Viewer-scoped DTOs, intents, semantic values, message references | .NET only |
| Windows client | `PocketEngine.Client` | Composition root, controls, input adapters, accessibility adapter, artwork provider, dialogs | App, Presentation |

**APP-1 [now]** The engine MUST NOT reference App, Presentation or Client.
**APP-2 [next P1b]** `PocketEngine.Presentation` MUST NOT reference the engine, WinForms or `System.Drawing`. This is the one assembly split the draft requires, because it is the only way to make "presentation exposes no engine types and no hidden data" true by construction instead of by convention.
**APP-3 [now]** `PocketEngine.App` MUST NOT reference WinForms or `System.Drawing`.
**APP-4 [next P3]** `PocketEngine.Client` MUST NOT reference engine namespaces outside the composition root (`Program.cs` and one `CompositionRoot` type). The file/namespace allow-list may only shrink. At P3 entry (2026-11-25) it is empty: `MatchForm` takes App `ContentCatalog`/`DeckHandle` values; `ReplayForm` takes App `ReplayContent`; instrumentation uses the App `ClientMetrics` port over the existing sink. `Program.cs` remains the concrete composition root and loads engine content. The source check rejects all non-root engine namespaces, including instrumentation references. `ChoiceEditor`, `DecisionPanel` and `MatchRenderer` do not use engine types. App content handles keep definition/recording interpretation in App; they do not authorize client-owned rules.
**APP-12 [now]** Projects under `src/` and `tools/` MUST target .NET 8 only, MUST NOT take NuGet packages and MUST NOT reference `clients/`. The root `global.json` pins the .NET 8 SDK, the root `NuGet.Config` clears every package source and `PocketEngine.sln` holds no `clients/` project. The .NET 10 SDK pin, the nuget.org feed and the Avalonia packages live only in `clients/`.
**APP-13 [now]** `PocketEngine.Client.Core` (Milestone 4 B1) holds the client logic that needs no UI: the session adapter (`ClientSession`, `DisplayStamp`), the choice and opening drafts, and the settings and New match picks. It lives under `src/`, so APP-12 applies to it, and it MUST reference only `PocketEngine.App`; its source MUST NOT name Avalonia, SkiaSharp, Android, WinForms, `System.Drawing`, the shared scene or engine namespaces. The shared Avalonia project references App and Client.Core only. The portable runner tests Client.Core on every platform CI runs.
**APP-14 [now]** `PocketEngine.Lan` (Milestone 11 N2 to N5) holds all code that talks to another device, and uses only what .NET includes. It lives under `src/`, so APP-12 applies to it. No other project under `src/`, `clients/` or `tools/` may open a socket. The engine, App, Presentation and the client core MUST NOT reference it: a table joins an `ISharedSeat` and cannot tell whether the match is in its own program. Only `PocketEngine.Client.Avalonia`, the client the desktop and Android hosts share, references it, and there only `LanPlay` uses it: the screens ask `LanPlay`, never a connection. A match outlives the connections under it: `LanLine` carries it over a lost one, and the seats at its ends do not know (N4). Nothing listens before a player hosts, and it stops when they stop hosting or their table shows another match. A guest's device asks the network for matches (`LanSearch`) only while the page to join one is on screen, and hears nothing but the answers to its own question.

D19 explicitly authorizes one shared Avalonia UI project and thin Desktop/Android host projects under clients/. Other splits still need a dependency reason. Engine/App/Presentation remain UI-free; graphics packages belong only to the new UI/host verification projects.

## 3. Component responsibilities

- **Composition root (Client).** Creates process-scoped services (content catalog, settings, artwork provider, diagnostics sink) and the match host. Knows concrete types.
- **`MatchController` (App).** Relocated from `PocketEngine.Client` in P1a. Orchestrates user intent, session commands, publication and save/restore/replay. Contains no WinForms code and no rules. It raises events on a captured `SynchronizationContext` (see APP-8). Intents moved to `PocketEngine.Presentation` in P1b; controller-owned decision/refusal, publication/history, busy and lifecycle state reside in App. View-local selection/drafts move into the full InteractionModel in P3.
- **`IMatchSession` (App).** The only path that advances or mutates a live match. See contract 3.
- **`InteractionModel` (App).** Selection, drafts and mode. Platform-neutral. See contract 4.
- **`BattlefieldProjector` (App).** Engine snapshot to Presentation DTOs. Never renders and never computes legality.
- **Views (Client).** Render Presentation DTOs and emit intents. `MatchForm` composes views; it does not own selection or targeting state (today it holds `_selectedCard`, `_benchSource`, `_energyRequest`, `_focusedDecision`).

**APP-5 [now]** Only the session submits actions or responses to the engine.
**APP-6 [next P1a]** A portable test host MUST be able to create a session, read presentation, submit an offered action or response, and observe the next publication without referencing WinForms. This is the acceptance test for the move of `MatchController`.
**APP-7 [now]** Interfaces are used only for real boundaries (session, artwork provider, settings store, clock) or test seams. No dependency-injection framework, mediator or MVVM framework. The internal `ILegacyActionSubmission` seam preserves raw-action fixtures/spikes while the public player port is typed; architecture tests require that seam to remain non-public.

## 4. Threading

**APP-8 [next P1a]** `MatchController` MUST document and enforce its threading rule: commands may be started from any thread; state it exposes changes only on the serialized execution context established at construction; events fire on that context. Use the UI context in the client and an explicit serialized test context in portable tests. A plain `SynchronizationContext` alone is not a serialization or thread-affinity guarantee. Views never marshal for it. Introduce this guarantee separately from the relocation, within P1a, preserving player-visible workflows.
**APP-9 [now]** No code in App or Presentation may call UI APIs.

P1a implementation (2026-11-21): `ControllerExecutionContext.CaptureCurrent` binds to the owner thread and an explicit derived synchronization context; null/plain contexts are rejected. The host supplies a genuinely serialized, thread-affine context and keeps its pump alive until close completes. Windows composition installs its UI context before constructing the controller; portable tests use a dedicated thread and queued context. Public async commands dispatch to that owner, awaited controller work captures it, and state setters/notification boundaries verify access. Foreign-thread dispatch fails before running a command. Async waits release the context, preserving busy rejection and close/drain interleaving rather than holding a context lock across the entire command. Observe controller state on that context (off-owner hosts can use `ExecutionContext.InvokeAsync`); views do not marshal controller events. Synchronous UI draft-change refusal clearing is now an awaited controller operation. The session's existing engine-command lock and unbounded AI work are unchanged P2b concerns.

Mechanical relocation and context enforcement were validated separately: the moved core/helper snapshots and initial Windows pass are retained under `TestResults/phase1a/relocation*`; dispatch is in a separate partial file. The opt-in detach helper is also portable App code and stays opt-in. Friendship is restricted to test assemblies for existing timing/spike hooks; the production client only reads the public metrics accessor. No App-to-Client reference is introduced. Seven portable host/coverage checks exercise APP-6/APP-8/OFR-13. Actual Linux execution was verified on 2026-11-21 by [CI #60](https://github.com/Almosttall13/Pocket-Engine/actions/runs/44931669818): all seven checks and the full portable suite passed on Ubuntu; the Windows job and native workflows also passed. P1a is complete in merged PR #10.

## 5. Ownership and lifetime

- Process scope: content catalog, settings, artwork provider, diagnostics sink. Owned by the composition root.
- Match scope: session, controller, interaction model. Owned by the match host. Replaced as a unit.
- View scope: controls, subscriptions, assigned images. Owned by the view.

**APP-10 [now]** A narrower scope MUST NOT outlive its owner. Once `SessionId` exists (SES-1), match replacement also invalidates the old session's identity before old match resources are disposed (SES-20). Today the controller disposes the old session and re-renders without an identity check.
**APP-11 [now]** Disposal is idempotent.

## 6. Enforcement

Checks, all in the portable suite where possible:

- Project-reference test: parse the `.csproj` files and assert APP-1 to APP-3.
- Source check: qualified engine namespaces (`Engine`, `Model`, `Actions`, `Ai`, `Events`, `Targeting`, `Effects`, `Util`) in Client source must fit the shrinking file/namespace allow-list above, including references outside using directives (APP-4). A text check is acceptable here because the rule is about namespaces, not behaviour.
- Public API check: every public type in `PocketEngine.Presentation` is in an allowed set of namespaces and none derives from or holds a `System.Windows.Forms` or `System.Drawing` type. This is largely automatic once APP-2 holds.
- Portable host test (APP-6).

## 7. Non-goals

MVVM, CQRS, plugin systems, and one assembly per logical box remain non-goals. Network transport was one until Milestone 11: it is allowed in `PocketEngine.Lan` alone (APP-14), for two devices on one local network. D19 supersedes the former prohibition on a replacement UI framework and adds only the specified shared UI/platform hosts.
