# Pocket Engine client audit — December 2026

**Status:** Reviewed 2026-12-12; the owner accepted the Milestone 4 it proposes. Analysis only: no code changed with this document.
**Revision audited:** `main` at `a1cf2e4` (2026-12-12), after the startup work accepted that day (about 4.0 s to the start screen on the Moto G Power, 1.2 s from Start to a playable deal). The A5 sign-off in PR #94 is not merged at the time of writing; nothing here depends on it.
**Companion:** the accepted [Milestone 4 roadmap](../roadmap/milestone-4-client-foundations.md) turns the findings below into phases.

This audit covers the cross-platform client: the Avalonia scene used by the Android, Windows and Linux hosts, its verification assemblies, and the two portable assemblies it consumes (`PocketEngine.App`, `PocketEngine.Presentation`). The engine itself is out of scope except where the client touches it.

## How the numbers were taken

- **Assemblies and references** come from the `.csproj` files and `clients/PocketEngine.Clients.slnx`.
- **Sizes and counts** come from a Roslyn syntax pass over every `.cs` file (no build needed): physical lines, types, methods (including local functions), fields, properties, lambdas, object creations, and *decision points* (`if`, `?:`, `case` and switch arms, loops, `catch`, `&&`, `||`, `??`, `?.`), a cyclomatic-complexity proxy. For partial classes, all partial files are merged into one type.
- **Type dependencies** are syntactic: type A depends on type B when A's declaration names B. Names that collide with nested private types (`Key`, `Entry`, `Face`) were removed by hand. This overcounts slightly (a name in a comment-free `nameof` counts) and never undercounts a direct use.
- **Behaviour claims** come from reading the code and are cited as `file:line`. Performance claims are marked **measured** (with the source) or **inferred from code** (not yet measured; B0 in Milestone 4 measures them).

## Summary

1. **The layering between assemblies is sound.** Engine, App and Presentation stay on .NET 8 with no UI references, and tests enforce it (`presentation-boundary`, `APP-` filters in `client-bootstrap.yml`). The problems are *inside* the one client assembly.
2. **`BattlefieldView` is the bottleneck for working on the client.** Across its 9 partial files it has 2,298 lines, 104 fields, 33 properties, 110 methods and 958 decision points, and it references 52 distinct project types. It owns 13 separate responsibilities. The partial files are not modules: `_session` is used in 8 of the 9 files and the language and text-scale fields in all 9.
3. **Every change notification rebuilds the whole scene.** `Build()` throws away the root grid, the stage, every card tile and card face, and the overlays, and rebuilds them, for each coalesced notification from the session (`BattlefieldView.Live.cs:20-43`, `BattlefieldView.cs:139-217`). After each layout pass, `AcknowledgeLayout` walks the visual tree three or more times (`BattlefieldView.Live.cs:44-72`). Drag frames are measured and fine. What happens when a publication arrives (opponent moves, choice edits) has never been frame-measured.
4. **A second pixel cache sits outside the artwork ledger.** Printed Full cards are baked into a static cache with its own 24 MiB budget (`card-parts.json:84`), separate from the 16 MiB Android artwork ledger that A5 measured (`App.cs:29-30`). The A5 resource cohorts (2026-12-05/06) predate printed cards (2026-12-11). Nothing reports the bake bytes.
5. **Lifecycle is implicit.** The table's state is spread over about 20 flags in the view and session, guarded by a generation counter (16 capture sites, 27 checks), with no written transition table.
6. **Input is spread across 8 files** with duplicated gesture thresholds. Gestures call the session directly, with no modality-neutral intent layer in between.
7. **The client logic that could be tested portably is not.** `ClientSession`, `DisplayStamp` and choice-draft logic need no Avalonia, but they live in the Avalonia assembly. That code only runs in the headless smoke harness, on Windows CI only. No CI job runs the client on Linux.

---

## 1. Dependency map

### 1.1 Assemblies

| Assembly | Target | Project references | Packages | Files | Lines |
| --- | --- | --- | --- | --- | --- |
| `PocketEngine` (engine) | net8.0 | none | none | 129 | 19,135 |
| `PocketEngine.Presentation` | net8.0 | none | none | 9 | 344 |
| `PocketEngine.App` | net8.0 | Engine, Presentation | none | 45 | 4,545 |
| `PocketEngine.Client.Avalonia` | net10.0 | App | Avalonia, Avalonia.Themes.Fluent (12.2.1) | 40 | 8,082 |
| `PocketEngine.Client.Desktop` | net10.0 | Client.Avalonia | Avalonia.Desktop | 1 | 14 |
| `PocketEngine.Client.Android` | net10.0-android | Client.Avalonia, Client.ResourceProbe (verification builds only) | Avalonia.Android | 2 | 91 |
| `PocketEngine.Client.ResourceProbe` | net10.0 | Client.Avalonia | none | 1 | 315 |
| `PocketEngine.Client.Smoke` | net10.0 | Client.Avalonia, Client.ResourceProbe | Avalonia.Headless, Avalonia.Skia | 17 | 3,969 |

`PocketEngine.Client.Avalonia` grants `InternalsVisibleTo("PocketEngine.Client.Smoke")` (`AssemblyInfo.cs:3`). The portable test runner (`PocketEngine.Tests`, net8.0) references App but cannot reference any client assembly.

```mermaid
flowchart BT
    subgraph portable["Portable, .NET 8, no packages"]
        Engine["PocketEngine<br/>19,135 lines"]
        Presentation["PocketEngine.Presentation<br/>344 lines"]
        App["PocketEngine.App<br/>4,545 lines"]
        Tests["PocketEngine.Tests"]
    end
    subgraph client[".NET 10 client island"]
        Scene["Client.Avalonia<br/>8,082 lines, 40 files"]
        Desktop["Client.Desktop<br/>14 lines"]
        Android["Client.Android<br/>91 lines"]
        Probe["Client.ResourceProbe<br/>315 lines"]
        Smoke["Client.Smoke<br/>3,969 lines"]
    end
    App --> Engine
    App --> Presentation
    Tests --> App
    Scene --> App
    Desktop --> Scene
    Android --> Scene
    Android -. "verification APKs only" .-> Probe
    Probe --> Scene
    Smoke --> Scene
    Smoke --> Probe
```

**Reading.** The hosts are as thin as the D19 decision intended: 14 and 91 lines. All client behaviour sits in one assembly. Within it, the only way to reach the client's logic in a test is through a live Avalonia control tree.

### 1.2 Major classes inside the client

The 40 files of `PocketEngine.Client.Avalonia` group into six clusters. The arrows are the dependencies that matter for refactoring (the full list is in the appendix).

```mermaid
flowchart LR
    subgraph host["Hosts and composition"]
        AppC["App (static process state)"]
        Main["MainActivity / Program"]
    end
    subgraph session["Session adapter"]
        CS["ClientSession"]
        DS["DisplayStamp"]
    end
    subgraph scene["Scene (one class, 9 partial files)"]
        BV["BattlefieldView<br/>2,298 lines"]
    end
    subgraph layout["Layout"]
        Stage["BattlefieldStage"]
        Hand["HandFan / OpponentHandFan"]
        TL["TableLayout"]
        Anchor["AnchorPanel"]
    end
    subgraph widgets["Card and choice widgets"]
        Tile["CardTile"]
        Face["CardFace"]
        Printed["PrintedCard + PrintedCards (static bake cache)"]
        Insp["CardInspection"]
        CSurf["ChoiceSurfaces + ChoiceDraft"]
        Icons["SemanticIcons / EnergyText"]
    end
    subgraph resources["Resources and content"]
        Art["ArtworkCache / LeasedArtwork / ArtworkFolder"]
        Parts["CardParts / CardTemplates"]
        Res["SceneResources / ClientContent"]
        Text["SceneText / SceneTextBlock (static cache)"]
        Theme["ClientTheme / ClientFonts"]
    end
    subgraph diag["Diagnostics"]
        Trace["StartupTrace / StartupWarmup"]
        Err["ClientErrors (static event)"]
    end
    Main --> AppC --> BV
    AppC --> CS
    BV --> CS
    BV --> Stage
    BV --> Hand
    BV --> Tile
    BV --> Insp
    BV --> CSurf
    BV --> Printed
    BV --> Res
    BV --> Text
    BV --> Trace
    BV --> Err
    CS --> AppLayer["PocketEngine.App: MatchController, PreparedMatchCatalog, EnglishTextResolver"]
    Stage --> Tile
    Stage --> TL
    Tile --> Face
    Insp --> Face
    Face --> Printed
    Face --> Art
    Printed --> Parts
    Face --> Parts
    CSurf --> CS
```

Fan-out (distinct project types a type names) and fan-in (types naming it), for the client's largest types:

| Type | Fan-out | of which Presentation | of which App | Fan-in |
| --- | --- | --- | --- | --- |
| `BattlefieldView` | 52 | 20 | 1 | 14 (App, ResourceProbe, 12 smoke checks) |
| `CardFace` | 21 | 3 | 0 | 8 |
| `BattlefieldStage` | 20 | 5 | 0 | 3 |
| `ClientSession` | 18 | 8 | 5 | 16 |
| `CardInspection` | 16 | 2 | 0 | 5 |
| `PrintedCard` | 12 | 4 | 0 | 4 |
| `ChoiceDraft` | 12 | 8 | 0 | 3 |

**Reading.** Everything flows through `BattlefieldView`. It is the only type that depends on both the session and every widget, and almost every check reaches the client through it. The widgets underneath (`CardFace`, `CardTile`, `ArtworkCache`) have narrow, mostly one-way dependencies and are in good shape.

Two layering leaks reach through the adapter into the App controller: `_session.Controller.Interaction.CanSubmit` (`BattlefieldView.Choice.cs:122`, `:130`; `BattlefieldView.Opening.cs:85`), `_session.Controller.Closing` (`BattlefieldView.Live.cs:23`) and `session.Controller.Interaction.Draft` (`ChoiceSurfaces.cs:52`).

### 1.3 Update path at run time

```mermaid
sequenceDiagram
    participant Eng as LocalGameSession / engine
    participant MC as MatchController (App)
    participant CS as ClientSession
    participant BV as BattlefieldView
    participant AV as Avalonia layout
    Eng->>MC: publication / command state / draft change
    MC-->>CS: ViewChanged, CommandStateChanged or Interaction.Changed
    Note over CS: on ViewChanged: projects English AND Spanish (ClientSession.cs:53-57)
    CS-->>BV: Changed (one untyped event)
    BV->>BV: SessionChanged: refresh button admissions, post Build at Render priority
    BV->>BV: Build(): new root, stage, hand, tiles, faces, overlays (BattlefieldView.cs:139-217)
    AV-->>BV: LayoutUpdated (every layout pass)
    BV->>BV: AcknowledgeLayout: walk tree (bind gestures, tile cues, choice holes), position overlays
    BV->>CS: Acknowledge(surface, stamp)
    Note over BV,CS: CanAdmit(stamp) becomes true only now; input admitted
```

The admission design is good and should be kept: input is admitted only for the publication that is actually laid out on screen (`ClientSession.cs:63-68`). What costs is how the view is refreshed: one untyped `Changed` event and a rebuild of everything.

---

## 2. Complexity and responsibility assessment

### 2.1 Largest source files

Client assemblies and the App files the client drives, by physical lines. *DP* = decision points. *Longest* = longest method in lines.

| File | Lines | Methods | Fields | DP | Longest method | Verdict |
| --- | --- | --- | --- | --- | --- | --- |
| `Client.Avalonia/CardFace.cs` | 760 | 44 | 24 | 239 | constructor, 93 | Keep together; extract text fitting |
| `Client.Avalonia/PrintedCard.cs` | 746 | 48 | 13 | 148 | `Rows`, 98 | Split: renderer vs. static bake cache |
| `App/MatchController.cs` (+7 partials, 1,014 total) | 744 | 39 | 30 | 256 | `PublishView`, 65 | Out of scope for M4; watch |
| `Client.Avalonia/BattlefieldView.Choice.cs` | 571 | 26 | 14 | 213 | `ListTray`, 86 | Split (choice presenter) |
| `Client.Avalonia/BattlefieldView.cs` | 510 | 28 | 43 | 190 | `Build`, 79 | Split (coordinator, overlays) |
| `Client.Avalonia/BattlefieldStage.cs` | 445 | 28 | 14 | 76 | constructor, 139 | Keep; break up constructor |
| `Client.Avalonia/CardInspection.cs` | 386 | 15 | 10 | 95 | `Rows`, 116 | Keep; break up `Rows` |
| `Client.Avalonia/ArtworkCache.cs` | 352 | 21 | 24 | 89 | `Decode`, 70 | Keep as is (contract-bound, race-tested) |
| `Client.Avalonia/CardParts.cs` | 346 | 19 | 6 | 81 | `Parse`, 115 | Keep; move bitmaps under resource ledger |
| `Client.Avalonia/BattlefieldView.Gestures.cs` | 341 | 20 | 16 | 208 | `ShowPassivePreview`, 38 | Split (input system) |
| `Client.Avalonia/BattlefieldView.Live.cs` | 321 | 19 | 7 | 161 | `ShowOfferChooser`, 31 | Split (coordinator, intents) |
| `Client.ResourceProbe/ResourceWorkloadHost.cs` | 315 | 20 | 36 | 111 | `GalleryAsync`, 46 | Keep |
| `Client.Avalonia/ChoiceSurfaces.cs` | 234 | 18 | 4 | 82 | `IsSupported`, 20 | Split: `ChoiceDraft` to portable core |
| `Client.Avalonia/HandFan.cs` | 233 | 16 | 13 | 29 | 18 | Keep |
| `Client.Avalonia/ClientSession.cs` | 219 | 35 | 13 | 91 | 15 | Move to portable core |
| `Client.Avalonia/ClientTheme.cs` | 216 | 10 | 2 | 11 | `ButtonStyles`, 85 | Keep |
| `Client.Avalonia/BattlefieldView.Moments.cs` | 193 | 6 | 5 | 50 | `MomentOverlay`, 67 | Split (feedback presenter) |
| `Client.Smoke/ContractChecks.cs` … `InteractionChecks.cs` (4 files over 380) | 380–430 | 18–36 | — | 50–110 | `Run`, 348 (Interaction) | Restructure with B3/B4 |

The card renderer files (`CardFace`, `PrintedCard`) are large because drawing a card is a large job. They are cohesive and have narrow interfaces, so their size is not the main problem. The scene files are the problem: they are large *and* share state.

### 2.2 `BattlefieldView` in detail

| Measure | Value |
| --- | --- |
| Partial files | 9 (`.cs`, `.Choice`, `.Live`, `.Gestures`, `.Moments`, `.CoinBanner`, `.NewMatch`, `.Opening`, `.ErrorNotice`) |
| Lines inside the type | 2,298 (2,436 physical lines) |
| Fields (incl. constants) / properties / methods | 104 / 33 / 110 |
| Decision points | 958 |
| Lambdas | 225 across the partials (event handlers and admission closures) |
| `Build()` call sites | 7 |
| Generation guards | 16 `generation = _generation` captures, 27 comparisons |
| Admission closures | 13 `_admissions.Add` sites |
| Public members used only by checks | about 15 (`ChoiceShown`, `WaitingShown`, `CoinBannerText`, `PlayZone`, `PassivePreview`, …) plus 5 settable static timings (`MomentTime`, `CoinBannerTime`, `RevealBannerTime`, `FirstTurnBannerTime`, `ErrorNoticeTime`) |

**Responsibilities currently owned by `BattlefieldView`** (13):

1. View lifecycle: attach, detach, suspend and resume, scope change, closing (`BattlefieldView.cs:78-130`, `.Live.cs:20-43`, `:73-92`).
2. Session binding and input admission refresh (`.Live.cs:44-72`, `_admissions`).
3. Scene composition: a full rebuild of the visual tree per notification (`BattlefieldView.cs:139-217`).
4. Responsive layout: docking side panels on wide windows, edge tabs on narrow ones (`BattlefieldView.cs:241-283`).
5. Drawers: menu, Settings, Concede, Battle Log, match status, New match (`BattlefieldView.cs:297-462`, `.NewMatch.cs`).
6. Card inspection and the C1 action rows (`BattlefieldView.cs:463-509`, `.Live.cs:196-309`).
7. The offer chooser, including the two-step retreat flow (`.Live.cs:161-191`).
8. Choice treatments: Board, Hand, List and Confirm layouts, the spotlight dim, the banner, the eye, and the text-list fallback (`.Choice.cs`).
9. Opening placement (`.Opening.cs`).
10. Input: hover and hold preview, card, Energy and pick drags, the play zone, multi-pointer cancel, Back and Escape (`.Gestures.cs`, plus handlers in four other files).
11. Feedback: card moments, coin, reveal and first-turn banners, the waiting pill, the error notice and the result banner (`.Moments.cs`, `.CoinBanner.cs`, `.ErrorNotice.cs`, `.Choice.cs:343-406`).
12. Resource scheduling: prebaking printed cards for the cards in view (`BattlefieldView.cs:223-238`).
13. Startup instrumentation: measure and arrange timers per phase, milestones (`BattlefieldView.cs:35-37`, `:59-77`, `.Live.cs:50-69`).

**Shared state across partials.** Of the fields declared in `BattlefieldView.cs`, `_spanish` and `_textScale` are read in all 9 partial files, `_session` in 8, `_attached` in 7, `_generation`, `_scenes` and `Presentation` in 6. Choice and gesture state is also shared both ways: `_choiceTargets`, `_choiceLayout` and `_opening` are each used in 4 files, `_dragPointer` in 3, `_handExpanded` in 4. A change to a choice treatment can break drag-and-drop, and the reverse. Nothing in the type system shows this.

**Methods above 50 lines or 25 decision points:** `ListTray` (86 lines / 21 DP), `Build` (79 / 44), `NewMatchContent` (74 / 19), `MomentOverlay` (67 / 16), `AddCoinBanner` (58 / 34), `ShowChoice` (58 / 31), `OpeningTray` (56 / 14), `PositionChoice` (55 / 27), `ChoiceTextList` (54 / 26), `DragReleased` (25 / 25).

### 2.3 Concern by concern

**Rendering and scene complexity.** Confirmed. The scene is one class with 13 responsibilities. Partial files split the text but not the state.

**Rendering performance and resource pressure.**
- *Measured:* drag frames pass on the phone (median 16.54 ms, p95 16.68 ms) and on the 2 GiB emulator. Artwork peaks stay under 16 MiB in the A5 cohorts. Phone PSS sampled between 226,139 and 277,501 KiB (about 220–270 MiB) across the A5 runs (cross-platform roadmap, A5).
- *Not measured:* frame time while a publication arrives. Each one runs `Build()` plus several full visual-tree walks per layout pass. Drags never trigger a rebuild, so the passing drag numbers do not cover this path.
- *Inferred from code:* `ClientSession` projects both languages on every view change (`ClientSession.cs:53-57`), doubling projection work for a table that shows one language. `PickSlotAt` walks the choice layer on every pointer move during a pick drag (`.Gestures.cs:188-202`).
- *Unaccounted memory:* printed-card bakes (24 MiB budget, static `PrintedCards`, `PrintedCard.cs:592-596`), the construction layers and per-type tinted copies in `CardParts` (`CardParts.cs:233-264`), and a transient 745×1040 `RenderTargetBitmap` (about 3 MiB) per bake (`PrintedCard.cs:667`). `App.ReportResources` reports only `ArtworkCache` and the text cache (`App.cs:37-47`).

**UI lifecycle and state synchronization.** The view holds `_attached`, `_suspended`, `_renderPending`, `_drawerMode` (6 values), `_dragPointer`, `_dragEnergy`, `_dragPick`, `_handExpanded`, `_waiting`, `_unsupported`, four startup-logged flags and `_docksPopulated`. `ClientSession` adds `_active`, `_sending`, `_validating`, `_starting`, `Started`, `Peeking` and `_displayed`. `MatchController` adds `Closing`, `Faulted`, `Busy` and `InputBlocked`. Transitions happen by bumping `_generation` and swapping `Content` (5 sites besides the constructor's placeholder). The behaviour is well tested by the smoke harness, but no single place states which combinations are legal. Two lifecycle behaviours look unintended on desktop:
- A Windows or Linux window that loses focus suspends the table and replaces it with "Paused" (`App.cs:98-99` → `.Live.cs:76-85`). That is the Android background rule applied to desktop focus.
- Language and text size live in view fields (`BattlefieldView.cs:16-17`, `:240`, `:415-416`). They are not persisted, so a recreated view or a restart returns to English at 1x. Deck picks, by contrast, are persisted (`NewMatchPreferences.cs`).

**Input architecture.** Pointer handling is spread over 22 handler registrations in 8 files. The movement threshold formula is copied (`CardTile.cs:81`, `.Gestures.cs:222`). Hold and hover delays (300 ms) are literals in `CardTile.cs:66` and `:74`. Six inline `PointerType.Mouse` checks pick modality-specific behaviour. Gestures call the session directly (`.Gestures.cs:156-165`, `:308-332`), so "what the player meant" exists only inside the handlers. Hit-testing for pick slots matches control *names* (`"choice_slot_"`, `"opening_slot_"`, `.Gestures.cs:196-197`), and `"parked_card"` is tested by name in 5 places.

**Modular architecture.** Below the scene, the widgets and resources are modular. The scene itself is not: there is no coordinator, renderer, interaction system, feedback system or resource manager as a separate unit. Section 4 proposes them.

**Event-driven presentation.** The App publishes immutable presentations, and `EventCuePresentation.Moments` already carries typed card events (`BattlefieldPresentation.cs:50-96`), which is the right base. On the client side, everything arrives as one untyped `Action Changed`. Moments and banners are reconstructed on every rebuild and timed against `Environment.TickCount64` and `DispatcherTimer` (12 timer uses in the assembly), with per-view "seen" sets (`.Moments.cs:27-50`). `ClientSession` already takes a `TimeProvider`; the view does not.

---

## 3. Technical-debt register

**Severity.** *High*: slows most client work now, or leaves a budget or correctness risk unmeasured. *Medium*: real friction or a latent risk with a workaround. *Low*: hygiene.
**Effort** (focused engineering time including verification; provisional, not a schedule): S ≤ 1 day, M 2–4 days, L 1–2 weeks, XL more than 2 weeks, done in stages.

| ID | Debt | Area | Severity | Evidence | Remediation | Effort |
| --- | --- | --- | --- | --- | --- | --- |
| TD-01 | `BattlefieldView` owns 13 responsibilities in one class | Scene | High | §2.2: 9 partials, 2,298 lines, 104 fields, 110 methods, 958 DP, fan-out 52; fields shared across up to 9 partials | Decompose into coordinator, table renderer, overlay host, choice presenter, feedback presenter and input system (§4); the view stays as a thin shell | XL |
| TD-02 | Full scene rebuild on every notification | Performance, state | High | `.Live.cs:20-43` posts `Build()` for any `Changed`; `BattlefieldView.cs:139-217` recreates stage, hand, tiles and overlays; `ClientSession.cs:155,157,182,184` notify on send start and end; draft and overlay continuity is re-derived after each rebuild (`BattlefieldView.cs:145-147`, `:210-212`) | Typed change events; keyed reconciliation of card tiles by instance id; rebuild only on scope change | L |
| TD-03 | Visual-tree walks after every layout pass | Performance | High (unmeasured) | `LayoutUpdated += AcknowledgeLayout` (`BattlefieldView.cs:55`); each pass walks the tree in `BindCardGestures`, `ApplyTileCues` and `EligibleRects` (`.Gestures.cs:83`, `.Choice.cs:478`, `:496`); `PickSlotAt` walks per pointer move (`.Gestures.cs:192`) | Keep a tile registry built once per render; acknowledge once per publication; a slot registry instead of walks | M |
| TD-04 | Printed-card bakes and card-part bitmaps outside the artwork ledger | Resources | High | `card-parts.json:84` budget 25,165,824 bytes in static `PrintedCards` (`PrintedCard.cs:592-601`); `CardParts` layer and tint bitmaps (`CardParts.cs:233-264`); ledger 16/64 MiB (`App.cs:29-30`); A5 cohorts dated 2026-12-05/06, printed cards landed 2026-12-11; not in `ReportResources` (`App.cs:37-47`) | Account bakes and parts in one process ledger, or at least report them; owner sets the combined Android budget | M |
| TD-05 | Both languages projected on every view change | Performance | Medium | `ClientSession.cs:53-57` | Project the shown language, the other on demand (Settings switch) | S |
| TD-06 | Lifecycle is implicit, about 20 flags and a generation counter | Lifecycle | High | §2.3 flag list; 16 generation captures and 27 checks; `Content` swapped at 5 sites (`BattlefieldView.cs:112,202`, `.Live.cs:26,32,82`) | An explicit surface and match-phase state machine with a documented transition table and invariant tests (§4.3) | L |
| TD-07 | Desktop focus loss suspends and blanks the table | Lifecycle | Medium | `App.cs:98-99` → `SurfaceChanged(false)` (`.Live.cs:76-85`) | Owner decision: keep suspension for minimize and Android background only | S |
| TD-08 | Language and text size not persisted, owned by the view | State | Medium | `BattlefieldView.cs:16-17`, `:240`, `:415-416`; `App.CreateBattlefieldView` constructs with defaults (`App.cs:89-91`) | A settings store beside `NewMatchPreferences`, read by the coordinator | S |
| TD-09 | Input spread over 8 files, thresholds duplicated, no intent layer | Input | High | 22 pointer handler registrations; `CardTile.cs:66,74,81` vs `.Gestures.cs:222`; 6 inline `PointerType.Mouse` checks; gestures submit directly (`.Gestures.cs:308-332`) | Pointer recognizer → gestures → hit test → intents (§4.4), with table-driven tests from the interaction table | L |
| TD-10 | Control names used as logic and as the test contract | Testability | Medium | `.Gestures.cs:196-199`; `"parked_card"` in 5 places; 84 distinct control names; the smoke harness calls `GetVisualDescendants` 114 times | Typed registries for slots and tiles; tests assert on coordinator and state-machine outputs, keeping a few name-based end-to-end checks | M |
| TD-11 | Static mutable state and test seams on production types | Testability, lifecycle | Medium | `App.cs:31-34,88` (`ProcessSession`, `SurfaceActive`, `SurfaceStateChanged`, `ViewFactoryOverride`); `PrintedCards` statics; `SceneTextBlock` static cache; `ClientErrors.Shown` static event; 5 settable static timings on `BattlefieldView` | A process-scoped `ClientHost` object owning these, passed to the coordinator; timings through `TimeProvider` | M |
| TD-12 | Feedback is wall-clock timed and rebuilt each time | Event-driven presentation | Medium | `Environment.TickCount64` (3 uses), `DispatcherTimer` (12 uses), per-view seen sets (`.Moments.cs:27-50`, `.CoinBanner.cs:27-32`) | A feedback queue keyed by session and event sequence, driven by `TimeProvider`, rendered by a feedback presenter | M |
| TD-13 | Scene reaches through the session into the App controller | Layering | Low | `.Choice.cs:122,130`, `.Opening.cs:85`, `.Live.cs:23`, `ChoiceSurfaces.cs:52` | Expose `CanSubmit`, `Closing` and the current draft on `ClientSession` | S |
| TD-14 | Portable client logic is only testable through Avalonia, and only on Windows CI | Testability | Medium | `ClientSession.cs`, `ContentFolder.cs`, `HostFolders.cs`, `NewMatchPreferences.cs`, `StartupTrace.cs` have no Avalonia usings; `ChoiceDraft` mixes logic with surfaces (`ChoiceSurfaces.cs:30-148`); the smoke harness runs on `windows-latest` only (`client-bootstrap.yml:46-65`); no Linux client job | A no-UI `PocketEngine.Client.Core` assembly tested by the portable runner; a Linux headless smoke job | M |
| TD-15 | Startup instrumentation woven into view code | Diagnostics | Low | `BattlefieldView.cs:35-37,59-77`; 4 logged flags; `StartupTrace` 7 calls in the view | Move into a diagnostics observer the coordinator calls at milestones | S |
| TD-16 | No continuous frame-time or memory profiling | Performance | High | Frames: `Measure-AndroidFrames.ps1` (SurfaceFlinger, manual, drag only); memory: `ReportResources` every 10 s on request; nothing in CI; A5 frame and memory numbers are tied to 2026-12-05/06 APKs | Perf counters plus a scripted headless scenario whose counts gate CI, with device timings reported, not gated (§4.5) | M |
| TD-17 | Fire-and-forget user flows | Errors | Low | `async void RunFlow` (`.Live.cs:93-101`) and `async void OnAttachedToVisualTree` (`BattlefieldView.cs:78`) | Route through the intent dispatcher with correlation ids for `ClientErrors` | S |
| TD-18 | Roadmap doubles as an evidence log | Docs | Medium | `docs/client` holds 537 KB of Markdown; the cross-platform roadmap's A5 section is a running log (the file is 37.5 KB) | Move A5 narrative into an evidence page; the roadmap keeps criteria and status | S |
| TD-19 | AOT startup profile drifts with code changes | Startup | Medium | The roadmap says `startup.aprof` names methods and must be re-recorded after large code changes; M4 moves most scene code | A documented re-record step at the end of each M4 phase that moves code | S |
| TD-20 | Smoke harness is one large hand-rolled program | Testability | Low | 3,969 lines, 452 `Require` calls, 14 `--x-only` switches in `Program.cs` | Keep the runner (D14 principle); split checks per component as §4 lands | M |

**What is in good shape and should not be reworked:** the assembly boundaries and their tests; the admission rule (input only for the displayed publication); `ArtworkCache` and `LeasedArtwork` (single worker, reservations before allocation, three races fixed with regressions); the immutable `BattlefieldPresentation`; the table layout loaded from data (`TableLayout`, `card-templates.json`, `card-parts.json`); and the thin hosts.

---

## 4. Proposed target architecture

### 4.1 Principles

- **Keep D19 and the dependency policy.** Avalonia with plain C# composition. No MVVM, DI or mediator framework (cross-platform roadmap, "Dependency and verification policy"). No XAML rewrite.
- **One-way flow.** Publication → scene state → rendering. Pointer and keys → gestures → intents → coordinator → session. Nothing renders from inside an input handler, and nothing submits from inside a renderer.
- **Deterministic quantities gate, wall-clock timings report** (Windows roadmap §2, contract 8 §8). Counts of rebuilds, walks and allocations can fail CI. Frame times and memory are recorded on devices.
- **Move first, then extend; small, behaviour-preserving steps.** Each step keeps the smoke harness and the portable suite green.

### 4.2 Components

```mermaid
flowchart TB
    subgraph hosts["Hosts (unchanged, thin)"]
        D["Desktop / Linux Program"]
        A["Android MainActivity"]
    end
    subgraph core["PocketEngine.Client.Core (new, no UI, portable tests)"]
        SM["SceneStateMachine<br/>surface + match phase + admission"]
        IR["IntentRouter<br/>rules: gesture + phase -> intent"]
        CD["ChoiceDraft / OpeningDraft logic"]
        FQ["FeedbackQueue<br/>moments, banners; TimeProvider"]
        ST["SettingsStore<br/>language, text size, deck picks"]
        CS["ClientSession (moved)"]
        PC["PerfCounters"]
    end
    subgraph sceneLayer["PocketEngine.Client.Avalonia"]
        HOST["ClientHost<br/>process-scoped: session, ledger, caches"]
        SC["SceneCoordinator<br/>owns state machine, typed changes, admission"]
        TR["TableRenderer<br/>stage + hand, keyed tile reconciliation"]
        OH["OverlayHost<br/>drawers, inspection, offer chooser; Back stack"]
        CP["ChoicePresenter<br/>Board/Hand/List/Confirm + opening"]
        FP["FeedbackPresenter"]
        IS["InputSystem<br/>pointer recognizer + hit tester"]
        RM["ResourceManager<br/>one ledger: artwork, printed bakes, card parts, text"]
        CR["Card renderer (kept together)<br/>CardTile, CardFace, PrintedCard, CardParts, CardTemplates, SemanticIcons"]
        LY["Layout (kept together)<br/>BattlefieldStage, HandFan, TableLayout"]
        BV["BattlefieldView<br/>thin shell: hosts layers"]
    end
    App["PocketEngine.App"]
    D --> HOST
    A --> HOST
    HOST --> BV
    BV --> SC
    SC --> SM
    SC --> CS
    CS --> App
    SC --> TR
    SC --> OH
    SC --> CP
    SC --> FP
    IS --> IR
    IR --> SC
    FP --> FQ
    TR --> LY
    TR --> CR
    CP --> CD
    CR --> RM
    SC --> PC
    HOST --> ST
```

### 4.3 What to extract and what to keep together

| Component | Built from today's code | Decision | Why |
| --- | --- | --- | --- |
| `PocketEngine.Client.Core` (assembly) | `ClientSession`, `DisplayStamp`, `MatchDecks`, the logic half of `ChoiceSurfaces.cs` (`ChoiceDraft`, `Classify`, `IsSupported`), `NewMatchPreferences`, opening-draft helpers from `.Opening.cs` | **Extract** | None of it needs Avalonia. It becomes testable by the portable runner on Ubuntu and Windows. Target net8.0 with no packages so it fits the root solution's policy. |
| `SceneStateMachine` | Flags in §2.3, `_generation`, `SessionChanged`, `SurfaceChanged`, `CheckWaiting` | **Extract (new)** | Makes lifecycle explicit and testable (below). |
| `SceneCoordinator` | `OnAttached`/`OnDetached`, `SessionChanged`, `AcknowledgeLayout`, `_admissions`, `RunFlow` | **Extract** | One owner of session binding, typed changes and admission. |
| `TableRenderer` | `Build` (stage and hand part), `Prebake`, `UpdateDocking`, `ShowHandExpansion` | **Extract** | Reconcile tiles by instance id instead of rebuilding. |
| `OverlayHost` | `OpenDrawer`, `CloseOverlay`, `Inspect`, `ShowOfferChooser`, menu, Settings and Concede contents, `.NewMatch.cs` | **Extract** | One overlay stack for Back and Escape; drawer contents become small builders. |
| `ChoicePresenter` | `.Choice.cs`, `.Opening.cs` | **Extract** | Four layouts and the opening share slots, banner and spotlight. |
| `FeedbackPresenter` + `FeedbackQueue` | `.Moments.cs`, `.CoinBanner.cs`, `.ErrorNotice.cs`, waiting and result banners | **Extract** | Event-driven, timed by `TimeProvider`, shown once per (session, event sequence). |
| `InputSystem` | `.Gestures.cs`, `CardTile` pointer handlers, Back and Escape handlers, overlay pointer handler | **Extract** | Modality-neutral gestures and intents (§4.4). |
| `ResourceManager` | `ArtworkCache` (unchanged inside), `PrintedCards` cache, `CardParts` bitmaps, `SceneTextBlock` cache, `App.ReportResources` | **Extract the wrapper, keep `ArtworkCache` intact** | One ledger and one report; `ArtworkCache`'s contract and race fixes stay as they are. |
| `ClientHost` | `App`'s static `ProcessSession`, `ProcessArtwork`, `SurfaceActive`, `ResourceTimer`, `ViewFactoryOverride` | **Extract** | Process-scoped object instead of statics; survives activity recreation the same way. |
| Card renderer | `CardTile` (minus input), `CardFace`, `PrintedCard`, `CardParts`, `CardTemplates`, `SemanticIcons`, `EnergyText` | **Keep together** | One renderer from data; cohesive, with narrow inputs. Trim `CardFace`'s constructor and `PrintedCard.Rows`. |
| Layout | `BattlefieldStage`, `HandFan`, `TableLayout`, `AnchorPanel` | **Keep together** | A4 requires one layout snapshot for both drawing and hit testing; splitting it would risk that invariant. |
| Content and theme | `SceneResources`, `ClientContent`, `ClientTheme`, `ClientFonts`, `StartupWarmup` | **Keep** | Startup-critical and recently tuned for the 4 s launch; leave alone in M4. |
| App layer | `MatchController` (8 partials, 1,014 lines), `LocalGameSession` | **Keep for M4** | Large but tested by 2,700+ portable tests; not where client friction comes from. |

**State machine (proposed).** Three small machines instead of one large one. The coordinator owns all three. Overlays and gestures each keep a small state of their own.

```mermaid
stateDiagram-v2
    direction LR
    state "Surface" as S {
        [*] --> Detached
        Detached --> Loading: attached
        Loading --> Ready: content loaded
        Loading --> LoadFailed: content error
        Ready --> Suspended: background (Android) / minimize (desktop)
        Suspended --> Ready: resumed (resynchronize first)
        Ready --> Detached: detached
        Suspended --> Detached: detached
    }
```

```mermaid
stateDiagram-v2
    direction LR
    [*] --> NoMatch
    NoMatch --> Starting: Start or New match
    Starting --> Opening: publication with an opening decision
    Starting --> Waiting: opponent goes first
    Opening --> Waiting: Ready submitted
    Waiting --> MyTurn: publication offers decisions
    MyTurn --> Targeting: source or Energy selected
    Targeting --> MyTurn: target submitted or cancelled
    MyTurn --> Choosing: publication with a pending choice
    Choosing --> MyTurn: choice submitted
    MyTurn --> Waiting: End Turn or action submitted
    Waiting --> Choosing: choice raised during the opponent's turn
    MyTurn --> Result: publication with a result
    Waiting --> Result: publication with a result
    Result --> Starting: Play again or New match
    MyTurn --> Starting: New match replaces the match
    Waiting --> Closed: controller closing
    MyTurn --> Closed: controller closing
```

The third machine is admission, which is orthogonal to the other two: `Unacknowledged` (new publication not yet laid out) → `Admitted` (`CanAdmit` true) → `Blocked` (busy, peeking, suspended, closing). It keeps today's exact `CanAdmit` rule.

**Invariants to test** (in Core, with a fake `TimeProvider` and a fake session):

1. No submission leaves the client unless admission is `Admitted` for the stamp that is displayed (today's A4 rule).
2. Leaving `Ready`, or a scope change, cancels any gesture and targeting, and closes overlays tied to the old publication.
3. Back pops the overlay stack first, then cancels targeting, then leaves peeking. It never abandons a required choice.
4. A publication with the same scope and token keeps drafts, inspection and the open drawer. A new token clears them.
5. Each feedback cue shows at most once per (session, event sequence), and its time keeps running across redraws and language changes.
6. `Closed` and `LoadFailed` admit no input.

### 4.4 Input independent of modality

```mermaid
flowchart LR
    P["Pointer / touch / pen"] --> R["PointerRecognizer<br/>one place for slop, hold 300 ms, hover 300 ms (mouse only)"]
    K["Keys: Enter, Space, Escape"] --> G
    B["Android Back"] --> G
    R --> G["Gestures<br/>Tap, Hold, HoverEnter/Exit, DragStart/Move/Drop, Cancel, Back"]
    G --> H["HitTester<br/>stage layout snapshot, target snapshot, slot registry"]
    H --> I["IntentRouter (Core)<br/>gesture + target + match phase -> intent"]
    I --> C["SceneCoordinator"]
    C --> S["ClientSession"]
```

Intents are the player's meaning, the same for mouse, touch and keyboard: `Inspect(card)`, `Preview(card)`, `SelectSource(card)`, `SelectEnergy`, `Target(card | bench slot)`, `PlayOnZone(card)`, `PickEntry(id)`, `PlaceOpening(card, slot)`, `SubmitChoice`, `EndTurn`, `OpenDrawer(kind)`, `Back`. The router's rules are a table that can be tested against the design package's [interaction table](../../../pocket-engine-client-design-package/docs/interaction-table.md) without a window. Modality decides only how the recognizer reads raw input; it never reaches the router.

### 4.5 Event-driven presentation and profiling

- **Typed changes.** The coordinator turns `ClientSession` notifications into `PublicationChanged(old, new)`, `InteractionChanged`, `BusyChanged`, `PeekChanged` and `SurfaceChanged`. Only a scope change rebuilds. A new publication in the same scope reconciles tiles. Interaction and busy changes update cues and admission only.
- **Feedback from events.** `EventCuePresentation.Moments` and the turn data feed the `FeedbackQueue`. The presenter draws what the queue says is live.
- **Profiling, end to end.**
  - *Counters (deterministic, gate in CI):* full builds, reconciled tiles, controls created, visual-tree walks, layout passes per publication, allocated bytes per publication (`GC.GetAllocatedBytesForCurrentThread`), and ledger bytes by owner (artwork, printed bakes, card parts, text). A scripted headless scenario (deal → opening → a few turns → choice → result) records them as a JSON artifact. Budgets are set from the B0 baseline.
  - *Timings (reported, not gated):* frame intervals from `TopLevel.RequestAnimationFrame` during publication bursts and drags, emitted as `PocketEngine.Perf` lines like `StartupTrace`. On devices, the existing `Measure-AndroidFrames.ps1` gains a "publication burst" workload next to the drag workload, plus PSS and ledger sampling through `ReportResources`.
  - This does not reopen the A5 re-measurement the owner deferred. It gives the project a standing harness, so a later re-measure is a short run.

---

## 5. Milestone 4

The milestone is proposed in its own roadmap page, [Milestone 4: client foundations](../roadmap/milestone-4-client-foundations.md). It has a main track (B0–B6) and independent side objectives, starting with the C2 card set release on 2026-12-16.

## Appendix: method notes and raw counts

- The Roslyn pass parsed 115 files in the seven assemblies listed in §1.1 (engine excluded). It counts syntax, so generated code, XAML and assets are not included (the client has no `.axaml` files).
- Fan-out counts distinct project-declared types named inside a type's declarations, across all its partial files. Types from Avalonia and the BCL are not counted.
- `BattlefieldView` field-to-partial usage (fields declared in `BattlefieldView.cs`, number of partial files using them): `_spanish` 9, `_textScale` 9, `_session` 8, `Presentation` 8, `_attached` 7, `_scenes` 6, `_generation` 6, `Artwork` 6, `Hand` 6, `_overlay` 5, `_model` 5, `Stage` 5, `_admissions` 4.
- Partial-file sizes: `.Choice` 571, `.cs` 510, `.Gestures` 341, `.Live` 321, `.Moments` 193, `.CoinBanner` 157, `.NewMatch` 155, `.Opening` 138, `.ErrorNotice` 50.
