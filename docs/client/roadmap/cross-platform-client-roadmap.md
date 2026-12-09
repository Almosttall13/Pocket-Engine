# Windows and Android client roadmap

Updated 2026-12-06 after native Android resource acceptance and cache repairs. Engineering and verification: Codex; product/release decisions and reference-device operation: User. This is the active roadmap for Avalonia under D19/D20. The [Windows roadmap](windows-client-roadmap.md) and its P0-P6 table retain legacy implementation/measurement history; those completed phases do not establish success for the new renderer.

## Decisions and scope

Use Avalonia with SkiaSharp board/card drawing, shared Scene and thin Desktop/Android hosts. Reuse portable Engine/App/Presentation boundaries. Required first playable is one deterministic prepared turn with inspection, an offered targeted action, one list-pick choice, End Turn, a deterministic Heuristic response and both public Energy previews under pocket-v4. Preview merged in main 8dc56f5 / PR #40. Concede/expanded events are separately owned work; do not implement duplicates or block this slice on them.

Names (Pokémon/attack/ability) use Gill Sans Nova Heavy, descriptions/rules/explanations Gill Sans Nova Book, and HP/damage and other numeric values Futura Heavy when a local font folder holds them; otherwise Inter ExtraBold, Inter Regular and Jost Black. All bundled fonts are SIL Open Font License; proprietary fonts are not stored in the repository. Card faces are composed at run time from card data and `card-templates.json`, with type-coloured gradient frames and type symbols drawn from SVG path data; card illustrations are read at run time from a local artwork folder and are not stored in the repository (missing art draws the neutral placeholder); Energy icons are drawn. English/Spanish at 1x/1.5x are required. Deferred: CJK, screen readers/announcements/full keyboard-only completion, animation, Auto, real timers, setup/Begin Match, retreat/evolution UI, knockout sequences, full-game/save/replay UI parity, automatic durable recovery, iOS and Linux.

Android 12 on Moto G Power (2022) is the phone reference. Process termination may lead to explicit prepared-fixture restart; surviving sessions synchronize after background/resume. Normal-art tests require registered visible illustrations; deliberate pressure tests may use text/frame fallback. Retirement of WinForms follows owner acceptance of this slice and deliberately reduces initially available workflows. No retirement or passing reference measurements are claimed now.

## Phase status and completion rules

| Phase | Required result | Status |
| --- | --- | --- |
| A0 Baseline and toolkit | Isolated current-main branch; approved packet/assets/fonts; scoped .NET 10/Avalonia packages; portable rules assemblies remain UI-free | Done |
| A1 Platform bootstrap | Both Release builds and font checks; native Windows launch; Android install/launch/resume and activity recreation | Done |
| A2 Prepared fixtures | v4 recordings made by real engine actions, replay/production-restore verified with both previews and intended action/choice available | Done |
| A3 Readable scene | 360x640, long Spanish names/prose at 1.5x, crowded hand and live numbers before decorative frames | Done |
| A4 Input and resources | Shared interaction table implemented; stale/duplicate/cancel routes; bounded raster leases through render completion and pressure | Done |
| A5 Slice acceptance | Required flow on Windows and Android, normal art plus separate pressure runs, named-device timing/memory/text evidence, clean target CI | Started |

These are not the legacy P0-P6 phases and are not automatically completed by the old coverage-name catalog. Use the [packet index](../../../pocket-engine-client-design-package/docs/index.md), [shared interaction table](../../../pocket-engine-client-design-package/docs/interaction-table.md), [render/cache contract](../../../pocket-engine-client-design-package/docs/rendering-and-cache-contract.md) and [asset inventory](../../../pocket-engine-client-design-package/docs/assets-and-fonts.md). Tests of portable authority/privacy/token invariants remain mandatory; adapt UI tests to new surfaces instead of treating old UIA/GDI results as current evidence.

Allowed statuses: Not started, Started and Done. A phase is Done only when all its success criteria have executed evidence or the owner records a specific scope revision. Missing observations stay pending. A0/A2 are complete on their stated local scope; neither claims gameplay or hosted-CI acceptance. Retain failures and distinguish automated checks, physical observations and owner decisions.

Sequence: A0 enables A1/A2; A3 consumes those inputs; A4 adds the complete turn; A5 accepts the result. Early scene work may proceed while the remaining A1 checks are completed, but milestone acceptance requires all phases. Begin profiling and resource-ownership checks during A3/A4. The slow bootstrap launch is an early A5 warning, not a failed functional A1 launch.

Evidence for each phase records revision/build configuration, toolchain, fixture/asset identity, environment, commands or steps, expected/observed results, failures and artifact locations. No later feature or full-parity gate is implied by this sequence.

## A0 — Integration baseline and approved inputs

Purpose: establish a reproducible branch and implementation contract.

Success criteria:

- Use an isolated branch from merged-main `8dc56f5`, including Energy Preview; preserve the original Windows checkout and uncommitted work.
- Scope .NET 10.0.404/Avalonia 12.2.1 to `clients/`; retain the portable .NET 8 solution/feed policy. Engine/App/Presentation remain free of Avalonia, Android and System.Drawing; root builds need no Android workload.
- Bundle only the selected Heavy/Book/Futura faces with explicit mappings, hashes and owner permission. Inventory supplied illustrations/icons and retain attribution; source archives/local toolchains are not runtime payloads.
- Reconcile governing docs with the prepared-turn scope, shared interactions, rendering/cache contract, Android 12 reference, deferrals and retirement rule. Pass relevant documentation/dependency-boundary checks.

Evidence: [bootstrap checkpoint](../../../clients/bootstrap-evidence.json), [asset/font inventory](../../../pocket-engine-client-design-package/docs/assets-and-fonts.md), [D19/D20](../architecture/decision-register.md). **Disposition: Done.**

## A1 — Windows and Android platform bootstrap

Purpose: prove the actual hosts, renderer and supplied fonts before building the battlefield.

Success criteria:

- Desktop/Android Release builds succeed with zero warnings/errors using pinned dependencies. Record SDK, Android workload/platform/build tools, Java, ABI and build options.
- Exact-font smoke resolves Heavy/Book/Futura at the intended weights without synthetic styles; accented Latin and numeric glyphs render without clipping/missing glyphs. Capture the setup view at 360x640 logical size.
- Launch the native Desktop host: verify the visible setup screen, minimum window bounds and clean close. A headless capture alone does not satisfy native launch.
- Install and cold-launch on Moto G Power (2022), Android 12/ARM64; verify visible fonts, Home/background/resume in the same surviving process and no fatal application-log messages.
- Explicitly recreate the Android activity: supply a fresh view without reusing a parented/disposed control or crashing. Record this separately from Home/resume; gameplay synchronization belongs to A4.
- Record package/startup observations and host workarounds. Keep `AndroidEnableMarshalMethods=false` until a separate on-device check proves generated marshal methods safe. Bootstrap timing does not pass A5's usable-board benchmark.

Evidence: both Release builds and exact-font/headless smoke pass. Native Windows launch, the 360x640 client viewport, card inspection/Escape and clean close were observed. The Android 12 reference phone passes installation, scene display and same-process Home/resume. An opt-in verification build explicitly destroyed activity 1 and created activity 2 with saved state; the new battlefield view rendered afterwards. The regular package omits this instrumentation. The initial native callback crash was corrected with dynamic JNI registration, a concrete application callback and explicit AppCompat theme. The original font-only cold launch took 5,630 ms; scene loading has additional measured cost and remains above target. **Disposition: Done for functional platform bootstrap; no A4 gameplay lifecycle or A5 timing acceptance is claimed.** See the [scene checkpoint](../../../clients/scene-evidence.json).

## A2 — Preview-enabled prepared fixtures

Purpose: make first-playable tasks repeatable without setup UI or hand-edited engine state.

Success criteria:

- Generate card/Energy, attack and representative list-pick recordings through real engine actions under `pocket-v4`; store seeds, action positions and hashes in the manifest. Do not relabel old v3 files.
- Verify replay and production restore with packaged rules/cards, the intended human decision and the offered action/choice at each task entry point.
- Verify both public future-Energy values in the restored view; keep current Energy, same-turn extras and future preview distinct. Loading does not resample RNG.
- Keep preparation metadata/internal state out of player-facing rendering input. Intended tasks do not require omitted setup/retreat/evolution/knockout routes.
- Provide a repeatable generator/validator command that fails on invalid restore, preview or task preconditions.

Evidence: [generator commands](../../../clients/README.md), [three verified recordings and manifest](../../../data/client-fixtures/manifest.json). **Disposition: Done.** UI display and continuous-turn execution are A3/A4 evidence.

## A3 — Readable composed scene

Purpose: communicate authorized state at phone size before decoration or gameplay wiring expands.

Success criteria:

- Extend App/Presentation with typed card rows, artwork identity, live HP/Energy/Tools/effects and executable-row identity. Verify Scene consumes immutable projected data without engine types/JSON, legality calculations or localized-label action lookup.
- Show both boards, hand/counts, HP, turn/waiting state, current attachable Energy and both public future previews. Keep opponent backs anonymous; distinguish printed/live state and unavailable preview from a prediction.
- Compose Board/Mini/Full tiers with registered art, solid-color frames and approved fonts. Full inspection exposes complete supplied rules and illustration credit; unfamiliar/missing templates retain neutral readable details.
- Verify 360x640 and 360x780 logical layouts, wide-window docking/drawers and reachable first/last crowded-hand cards. Use projected capacities instead of fixed points/Bench/hand assumptions.
- Capture English/Spanish at 1x/1.5x, including long names/prose, accents and numbers. No clipped essential text or unreachable actions; compact ellipsis has a working full-details route. Respect the rendering contract's text floors and render-scale sizing.
- Use synthetic Presentation galleries for extra points/Bench/hand/Tools and missing-art stress, separate from real playable fixtures; do not invent an unsupported engine ruleset.
- Establish immutable shared layout/hit-test snapshots, target-size raster requests and observable artwork accounting. No decode, shaping, font discovery or template parsing in paint callbacks.

Required evidence: projection/privacy checks, dimension/locale/text/render-scale screenshot gallery, art manifest and failure list. A font-only screen or permanently text-only scene cannot pass. **Disposition: Done.** The composed board renders typed card faces, registered PNG/WebP art, both public previews, Mini hand cards, scrollable inspection/rules/credit, wide panels and narrow drawers. Captures cover 360x640/360x780, English/Spanish, 1.5x text and synthetic six-Bench/15-card/long-text stress. Tests check symmetry, card/card and card/HUD collisions, hand/rules reachability, registered art and current-publication inspection authority. Early raster checks cover denial before allocation, coalescing, deferred-draw retention and zero ownership after teardown. Production hosts share one process ledger across recreated views.

Composition includes explicit mappings for all ten Energy icons and five conditions, external Tool tabs, effect/evolution counts and complete inspection details. The gallery adds long attack/ability rows, unknown-template/missing-art details and actual 2x render scaling, with all registered visible art required to load. The updated regular APK was reviewed on the Android 12 reference phone in English/Spanish and at 1.5x, with complete scrollable rules/credit. Physical testing found and corrected an empty-Bench touch hit area and low-contrast choice labels; touch regression and dark-theme capture checks pass. This closes A3's engineering readability exit; A4 interaction/resource acceptance and A5 owner acceptance remain separate.

## A4 — Playable turn, input and resource ownership

Purpose: connect the readable scene to real offered actions safely on mouse and touch.

Success criteria:

- Complete a continuous prepared turn: inspect, select an offered action/target, resolve a representative list-pick choice, update the authoritative board, End Turn and show the deterministic Heuristic response. Also exercise the card/Energy and attack task fixtures. Keep both public previews correctly bound across publications/turn changes; disconnected screenshots are insufficient.
- Implement the shared interaction table: hover/two-hold inspection, hold-versus-drag arbitration, valid/ambiguous/parked/outside-stage drops, explicit action selection, choice validation/peeking and layered Back/Escape. Selection/inspection alone do not submit; cancellation cannot undo an accepted action or abandon a required choice.
- Validate current offers, token, viewer/scope, busy/fault state and displayed publication before submission. Reject duplicate/stale/refused input without gameplay/RNG mutation. Preserve same-token drafts on passive redraw; retire old captures/overlays on scope change.
- Use the same immutable publication/layout for drawing and hit testing. Block and discard gameplay input during busy/catch-up; never buffer it. Exercise the monotonic 3-second watchdog/recovery path and record activation as a defect.
- Test background/screen lock and activity recreation with a live prepared session: cancel gestures, release nonvisible leases and resynchronize before input. After actual process loss, provide an explicit session-ended/reload-fixture route; never imply durable continuation or silently replace the turn.
- Enforce the render/cache contract: one ledger for cached/leased/in-flight/retiring pixels and reservations, reserve before allocation, bounded work, stale-result rejection and leases retained through render completion. Pressure/cancellation/fault/teardown checks show no premature disposal/leak and final zero owned artwork after shutdown.
- Keep gameplay text/targets/input usable under denied/missing art. Verify non-color state cues, safe focus and privacy; no prior viewer's text/art/offers or late completion may reappear in a new scope.

Required evidence: real-engine action/task traces, targeted checks and Windows/Android walkthroughs, lifecycle cases, ledger peaks/teardown and separate normal-art/pressure captures. Font-screen Home/resume does not establish gameplay lifecycle. **Disposition: Done — 2026-12-05.** The thin scene adapter uses the existing App controller and immutable publications, with deliberate Start/restart, offered actions, typed choices, target/drag/park/cancel flows, a displayed-layout admission gate and process-scoped session/cache ownership. Headless real-engine checks pass a continuous prepared turn with target/action/choice/End Turn/Heuristic response, plus attack and choice fixtures, stale/duplicate rejection, passive-draft retention, background admission and teardown. A fake monotonic clock verifies watchdog timing and that recovery never bypasses acknowledgement. Native Windows completes the continuous turn, including hand drag, Energy attachment, list selection/submission, choice peek/Escape and End Turn/opponent response.

Android physical evidence now includes a continuous prepared turn: touch Bench placement, Energy attachment, inspection, Serena's list choice, End Turn and the Heuristic response (turn 3 to 5). A selected choice survives Back, Home/resume in the same process, and explicit activity destruction/recreation with the same session identity. The final regular APK passes disclosed-card inspection/Back, choice submission and readable confirmation labels. Force-stop/relaunch verifies an explicit Start screen with no automatically resumed session; deliberate Start then opens a new prepared turn. Force-stop simulates process loss and is not an observed low-memory kill. Verification and ordinary APK hashes are recorded separately.

The final runtime also passes hold/movement and horizontal hand-pan arbitration, focus-safe hover placement, empty-slot non-color cues, parked/backdrop/outside-stage cancellation, second-pointer cancellation, eligible-target expansion, explicit ambiguity selection, busy/catch-up discard, choice peeking and stale-scope control rejection. Physical screen lock cancels an Energy draft while preserving the match; selecting a new action works after unlock. Live activity recreation retains the selected required-choice draft in the same session, followed by submission and turn completion. The final ordinary APK separately passes an Energy action and explicit Start after force-stop/relaunch; no verification instrumentation is present.

Resource checks enforce one worker and at most 32 queued unique requests, Full/Board/Hand priority, coalesced-consumer cancellation, reservation retention during an uninterruptible codec, delayed draw retention, bounded negative caching, injected worker/allocation failures and capacity-triggered renewal. A delayed completion cannot revive a retired scope. The scrolling 40-Board-plus-one-Full gallery at 1x/1.5x text and 1x/2x/1.25x render scales peaks at 6,420,992 accounted artwork bytes, with no normal-art denials. Separate pinned-pressure and denied-art captures retain readable targets and execute a real Energy action. All resource cases reach zero owned/reserved artwork after teardown. The shaped-run cache stays within 256 entries/2 MiB estimated cached payload; active line layouts survive eviction and oversized runs remain uncached. Framework line layouts/glyph atlases and total process memory remain separate A5 measurements. See the [source/APK-bound checkpoint](../../../clients/scene-evidence.json). This historical A4 checkpoint predates the A5 measurements below.

## A5 — Cross-platform acceptance and retirement decision

Purpose: accept the prepared-turn product on reference environments and make the release decision explicit.

Success criteria:

- Complete A0–A4. Run the prepared-turn tasks on Windows 10 VM (4 GB/2 vCPUs), Moto G Power (2022)/Android 12 and a 2 GB Android emulator. Record actual OS/build, hardware/ABI, display/render/text scale, fixture/artifact hashes, charging/cache state and results. Emulator observations do not certify the phone's GPU/thermal behavior.
- Demonstrate launch → inspection → offered action/target → choice → board update → End Turn → opponent response without developer intervention. Record failures, help and recovery. Normal runs load registered visible art; separate pressure runs demonstrate allowed frame/text fallback.
- Pass the matrix below, retaining raw samples/failures. Change a target only through a recorded owner decision; do not redefine endpoints after a slow run. The Android artwork cap remains provisional for validation, not an exemption.
- Pass clean hosted CI for both target builds, fixture validation, font checks and relevant portable/UI checks on the exact candidate revision. Local builds or a workflow file alone do not pass.
- Present task/text/lifecycle/pressure/performance evidence, package sizes and remaining limitations for owner acceptance. No missing or failed observation is silently accepted.
- Retire WinForms only after explicit owner acceptance of this prepared-turn slice. Retain historical source/evidence and record reduced workflows. **Done 2026-12-09:** the owner retired the WinForms client; its source and evidence remain in git history, and the requirements only its checks covered are listed in [verification exceptions](../architecture/verification-exceptions.md). Full-match parity is not an additional gate; later scope needs its own roadmap decision.

| Check | Success criterion | Measurement/evidence |
| --- | --- | --- |
| Drag frames | Median ≤33 ms; p95 ≤50 ms on phone, emulator and Windows reference | Five identical scripted 10-second drags; discard first warm-up, report remaining four and raw samples |
| Cold start | ≤4 s Android; ≤3 s Windows | Median of five force-stopped/new-process launches to first usable authorized board: text, targets, required previews and input ready. Record art/cache state; fallback does not replace normal-art acceptance |
| Artwork | ≤16 MiB Android (provisional); ≤64 MiB Windows | Actual physical pixel allocations/reservations/retained render consumers, not compressed sizes or cache-only totals. Exercise target-size 40-Board-plus-one-Full gallery under cache contract |
| Pressure survival | Five-minute scripted session on 2 GB emulator without kill or pressure restart | Configuration, denials/fallback, responsive text/input and logs. Accepted explicit fixture restart after OS process loss does not waive this deliberate survival gate |
| Readability | English/Spanish, 1x/1.5x, minimum 360x640; no missing glyphs/clipped essential text/unreachable actions | Normal/long-text/crowded-hand captures, Full inspection and physical walkthrough; compact ellipsis requires readable details access |
| Lifecycle/safety | No stale/duplicate submission, private-data exposure, disposed render use or false session continuation | Rejection/ownership tests plus surviving-session, recreated-activity and process-loss/reload walkthroughs |
| CI/packages | Fresh-checkout target builds/checks pass; candidate payloads identifiable | Hosted run links and build/package hashes. Report package size and process memory; no new private-byte/size cap is invented |

Use the active [measurement protocol](../../../pocket-engine-client-design-package/docs/Client%20stack%20spike%20protocol.md); historical candidate comparisons do not require reopening stack selection. Report font/runtime/driver/process overhead separately from artwork. **Disposition: Started; resumed 2026-12-05.** The non-AOT phone baseline is 18,416 ms median to a laid-out live publication with input admitted. Full Mono AOT with partial trimming improves the original A5 phone series to 12,746 ms; the original 2 GiB emulator series is 15,952 ms. Both fail the unchanged 4-second target. Totals include automated explicit Start, a 700 ms settling delay and polling latency; they are not GPU-present timestamps. Earlier failed/missed-Start and loaded-host runs remain separate in [A5 evidence](../../../clients/a5-evidence.json).

Established-baseline five-run SurfaceView present-interval measurements, excluding the first warm-up, pass the 33/50 ms drag target: phone median/p95 16.54/16.68 ms; emulator 16.69/21.38 ms. The emulator uses Android 12 x64, 2 GiB RAM/2 vCPUs, 720x1600/320 dpi, AEHD 2.2 and host GPU rendering on a GTX 1070. SwiftShader and hardware runs overlapping compilation are retained as diagnostic failures. Its five-minute inspection/locale/text/scroll workload completes 302.3 seconds/87 cycles in the same process, with 37 admitted-input resource samples, peak artwork 4,762,112 bytes and at most 256 cached text runs/317,184 estimated payload bytes. PSS is 212,258 KiB after 60 seconds idle and 223,609 KiB after the workload; RSS is 316,832/329,424 KiB. These are whole-process observations, separate from the artwork ledger. Phone memory/workload observations are recorded per APK in the checkpoint.

The phone also completes 304.9 seconds/73 cycles in the same process, with 23 admitted-input resource samples, peak artwork 4,681,728 bytes and at most 256 cached text runs/317,184 estimated payload bytes. Its idle/after PSS is 226,139/261,975 KiB and RSS is 313,174/352,988 KiB. These established-baseline normal-art observations remain separate from the later gallery and deliberate artwork-pressure cohorts below.

The native drag workload exposed a missing parked Mini after release. The new regression fails before the repair and passes afterwards; release now rebuilds the parked presentation. Repeated unchanged availability/target cues no longer allocate brushes during layout updates. A generated JSON-reader experiment failed semantic compatibility checks and was removed; established readers and recording identities remain intact. Both FullAot ABIs build without warnings/errors; the complete headless suite and 61 focused portable checks pass. Baseline remains the default build mode.

Clean [client CI](https://github.com/Almosttall13/Pocket-Engine/actions/runs/47596495211) and [general Windows/Ubuntu CI](https://github.com/Almosttall13/Pocket-Engine/actions/runs/47596495274) pass at `116f068`. The retained Windows loader accepts safe set-folder artwork while rejecting path escapes. The portable shutdown check now awaits both shared failures without requiring dispatcher-wrapper completion order; joined cleanup and closed-session checks remain. Later revisions require their own CI results.

The host-only startup diagnostic separates card loading, first/cached content identity, recording parsing and replay/final-state verification, with a warmed production restore and required previews. Its 868-card catalog and first identity measurement help attribute work; host timings and allocation deltas do not pass Android or Windows reference targets. CI retains the diagnostic report.

The newer startup-overlap builds start the shared content task during application initialization. Five-launch early/control medians are 11,689/12,348 ms on the phone and 14,514/16,356 ms on the 2 GiB emulator, improving this run by about 5%/11%. Both still fail the unchanged 4-second target. All catalog, replay/compatibility and preview checks remain; no lighter fixture or deferred live-input endpoint is substituted. Native emulator Energy attachment, live Home/resume and cold-load background/resume pass; cold resume still requires explicit Start. `StartupOverlap` in A5 evidence binds these observations to the tagged APKs. The established baseline's frame/memory results remain separate; final acceptance must cover its chosen revision. The first phone attempt was invalid because the screen locked during the build, and its failure/partial log is retained. The harness now rejects locked screens before timing a launch.

Continued 2026-12-06: detailed native timings identify save writing as a larger cost than final-state SHA-256. Generated writer metadata, with the existing reflection reader and exact-byte regression coverage, gives five-launch candidate/control medians of 11,206/11,664 ms on the phone and 12,265/14,095 ms on the emulator (about 4%/13% lower). Save writing falls from 1,078 to 574 ms and 1,765 to 672 ms respectively. `StartupSerialization` retains corrected APK/source identities, all samples, nested stage timings and checks separately from the earlier prototype and baseline frame/memory observations. The comparison is fixed-order and descriptive. The full 2,725-test engine suite passes; the startup target remains 4 seconds and A5 remains Started. Catalog parsing and framework initialization remain candidates for further measured work.

The subsequent catalog/layout pass keeps the reflection reader and starts preparing its reusable contracts before Android platform setup. Compact docks construct their contents when needed, and direct startup JSON writing avoids diagnostic reflection setup. Final five-launch medians are 10,722/12,474 ms on phone/emulator, compared with unchanged `b960a78` builds at 11,450/13,022 ms (about 6%/4% lower in this run). Preparation still takes 2,792/4,388 ms, partly overlapping startup, with 1,500/3,187 ms of content wait; parsing-stage reductions cannot be treated as equal whole-process savings. `StartupCatalogLayout` binds samples and checks to the tagged APKs and records instrumented controls/prototypes separately. Initial resolver counters included nested spans and are excluded from exclusive-cost claims. All catalog validation, recorded identities/final states, both Energy previews and explicit Start remain required. Neither 5 seconds nor the unchanged 4-second acceptance target is met; A5 remains Started. Prior native frame/memory observations stay attached to their original APKs.

Native resource acceptance continued 2026-12-06 on runtime source `1b6a4740d53293287e3d5d3ac0c6c10d62afed68e56468fe53c756739370490f`. Separate verification APKs use the production controls, codec, cache and compositor. Both targets visit forty Board samples plus one Full in English/Spanish at 1x/1.5x text, without normal-art denial. A separate 1 KiB denial playlet completes Energy attachment and the turn 3 to 5 Heuristic response with both previews. The five-minute workload pins real rasters within the normal 16 MiB ledger, then releases those pins internally after 330 seconds from first input admission. The same held Full inspection renews without touch, intent, surface transition or control replacement. All three mode teardowns reach zero owned/reserved artwork and live leases; 39 separate samples per target show the unused App artwork ledger stays zero.

| Native resource cohort | Render scale | Normal gallery peak bytes | Pinned-pressure duration / cycles | Accounted artwork peak bytes |
| --- | --- | --- | --- | --- |
| Moto G Power (2022), Android 12 | 1.75x | 4,915,840 | 303.3 s / 54 | 16,767,616 |
| Android 12 x64 emulator, 2 GiB / 2 vCPUs | 2x | 5,347,328 | 305.0 s / 57 | 16,773,632 |

Both peaks stay below 16,777,216 bytes; observed text-cache maxima are 256 entries/289,408 estimated bytes. At pressure300/released, phone PSS is 277,501/272,967 KiB and emulator PSS is 254,135/234,487 KiB. These are sampled whole-process values, separate from accounted artwork. This is pinned artwork-budget pressure, not an OS-wide low-memory/LMK simulation; the guest's zero Graphics reading does not measure all host GPU memory. `NativeResourceWorkloads` in [A5 evidence](../../../clients/a5-evidence.json) retains package/source identities, samples, captures and failures. Ordinary FullAot ARM64/x64 APKs exclude the probe payload, ignore its intent, and pass Energy attachment plus same-process Home/resume. Their single functional launches do not establish five-run startup or drag/memory acceptance.

The workload exposed three races: fresh consumers joining abandoned decodes, capacity notifications cancelling an in-flight renewal, and decoded rasters being evicted before consumer leases were delivered. Gated regressions fail before each repair and pass afterwards. The decoder now retains a worker pin through handoff and publishes only after native decoder/pixel-lock disposal. The full headless suite, including 2x workload checks and replacement-surface retirement, passes; 61/61 selected portable/document checks, 158 artwork registrations and the desktop Release build pass. Failed telemetry framing, stale inspection sampling and earlier runtime/gallery attempts remain recorded separately; later successful cohorts do not erase them.

The Windows 10 reference VM is unavailable; the owner expects it later. A self-contained x64 reference ZIP with payload hashes is prepared. The current 24 GB Windows host is diagnostic only. Final ordinary-candidate startup/frame/reference measurements, exact-commit hosted CI and owner acceptance remain explicit gates. Continue startup profiling and the VM matrix; do not lower targets or retire WinForms by inference. A5 remains Started. Preserve A4's source/APK-bound checkpoint as historical evidence; later A5 binary identities are separate.

## Dependency and verification policy

The root engine solution stays on its existing SDK/offline feed policy. clients/global.json scopes .NET 10 to new UI builds; clients/NuGet.Config enables the official package feed for explicitly approved Avalonia packages. Engine/App/Presentation acquire no Avalonia, System.Drawing or Android reference. Root solution builds need no Android workload. Explicit new shared UI/Desktop/Android projects replace D14's former one-new-assembly constraint under D19; no mediator, DI or MVVM framework is added.

`PocketEngine.Client.ResourceProbe` is an optional verification assembly over the production controls/cache and App controller. Only headless tests and explicitly enabled Android verification packages reference it. Ordinary Android packages exclude its payload and workload intent; their normal root/layout remains unchanged. Package-role checks run locally and in the hosted FullAot matrix. Verification APK results remain separate from ordinary reference performance acceptance.

D20 defers screen readers, announcements, full keyboard-only completion and associated accessibility walkthroughs. Preserve ordinary Back/Escape, safe focus, non-color selection/error feedback, privacy and stable semantic test identities. Existing INT/PRS IDs are retained for historical coverage; their UIA implementation does not dictate a TalkBack/UIA tree for this slice.

The A5 matrix centralizes working performance/text targets and their endpoints. No new performance pass or owner approval is inferred from documenting them. The phone artwork budget remains provisional; record any revision and its supporting evidence. Reference performance and physical launches require actual observations, not a successful compile.

## A4 checkpoint — 2026-12-05, before A5 measurements

Both Release targets built with zero warnings/errors. Exact-font, presentation-gallery, real-engine playable, mouse/touch edge-case, artwork-resource and shaped-run cache checks passed. Three v4 fixtures retained replay/restore and previews; 61/61 selected portable checks passed from a 2,723-test catalog. Windows and Android completed the prepared turn, with phone screen-lock, recreation and process-loss observations. [Historical bootstrap](../../../clients/bootstrap-evidence.json) and [A4 scene evidence](../../../clients/scene-evidence.json) retain that source/APK scope. The then-ordinary host logged 9,534 ms resource/projection work and an activity-start timeout before eventual display; A5's newer process-to-input series above supersedes that component-only startup observation. WinForms remains available pending owner acceptance.
