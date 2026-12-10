# 8. Application Lifecycle and Diagnostics Contract

**Migration scope — 2026-12-04:** D19/D20 and the [cross-platform roadmap](../../roadmap/cross-platform-client-roadmap.md) govern the new Avalonia UI. Existing engine/App/Presentation authority/privacy/token invariants remain. WinForms controls, Bitmap/GDI ownership and UIA evidence below describe the legacy adapter. Apply [the packet's shared contracts](../../../../pocket-engine-client-design-package/docs/index.md) for the new renderer, platform lifecycle, exact fonts and artwork budgets; screen-reader/full-keyboard/announcement obligations are deferred without dropping cancellation, state clarity or semantic test identities.


**Status:** Approved working baseline, 2026-11-17; implementation and remaining decisions stay phased
**Owner:** Windows client team; engine team supplies engine diagnostics
**Replaces:** Application lifecycle and settings, Diagnostics and verification (second draft). Verification moved to [verification.md](../verification.md).
**Related:** Session (3), Match files (7), Image ownership (6)

## 1. Purpose

How the process starts, keeps its data, shuts down, and tells people (players and developers) what went wrong without leaking hidden state.

## 2. Scopes

Process (settings, content catalog, artwork provider, diagnostics sink), Match (session, controller, interaction model), View (controls, subscriptions, images), Operation (a token-carrying async task). A narrower scope never outlives its owner.

## 3. Startup

Today `Program.Main` finds the `data` folder by walking up from the executable directory, loads cards, rulesets v3 and v2, decks and artwork, then runs the form, with one try/catch around all of it.

**LIF-1 [next P6]** Startup is staged and each stage reports a typed result: resolve paths; load settings (defaults on failure); start diagnostics; load content and rulesets (failure blocks play with an actionable message); load artwork (failure degrades to placeholders); compose services; show the window.
**LIF-2 [next P6]** Paths come from one service. The working directory is not assumed writable. Settings, user data (saves, diagnostics), installed content and temp files are separate locations.
**LIF-3 [now]** Missing artwork is never reported as missing rules data.
**LIF-4 [next P0]** Install the process-level unhandled-exception handlers for the UI thread and tasks so an unexpected error is logged with correlation data and shown without a stack trace. Implemented in the P0 quick fixes: UI, unobserved-task and terminal AppDomain handlers route through the process-owned reporter. Safe messages have reference IDs; full exceptions stay in a 64-record in-memory diagnostic ring and diagnostic Trace output. Background notifications marshal to the UI context. No application disk logger or telemetry is configured; records last for the process lifetime. Terminal runtime failures may end the process before a queued notification is delivered. Since 2026-12-10 the cross-platform client does the same through `ClientErrors` (installed by `App.Initialize` for desktop, Android and the headless checks): UI-thread, unobserved-task and terminal AppDomain failures, and failed table operations, keep an 8-character reference and the full exception in a 64-record in-memory ring and Trace output, and the table shows "Something went wrong. Reference …" without a stack trace or message text. `ContractChecks` in the client smoke suite carries the automated coverage.

## 4. Settings

**LIF-5 [next P6]** Settings are user preferences, never match state. They have a schema version, safe defaults, atomic writes, validation and clamping, and tolerate unknown or corrupt values.
**LIF-6 [now]** Settings never affect legality, randomness, action IDs or replay results.
**LIF-7 [next P0]** System-derived accessibility preferences are distinguished from explicit app overrides, with documented precedence. The P0 quick fix reads the client-area animation setting (Windows "Animation effects") with `SystemParametersInfo` and `SPI_GETCLIENTAREAANIMATION`; API failure defaults to reduced motion. No WPF dependency is added. Re-read on `SystemEvents.UserPreferenceChanged` and when the window is shown. An explicit app checkbox override wins until **Use system motion** is selected; settings persistence remains P6. Automated Windows checks cover system changes on the UI context, override precedence/reset and the native default. User reported real-machine preference propagation on both reference machines on 2026-11-19 (MC-11), without a perceived visual difference. Automated cue checks supplement that scoped evidence; broad MC-5 remains incomplete.
First-release preference candidates: language (D3 plumbing accepted; available translations may be partial), window size/position, reduce motion, developer-tool visibility.

## 5. Replacement and shutdown

**LIF-8 [next P2a]** On match replacement: stop accepting input, advance the view generation and invalidate the session, cancel match-scoped work, close the old session, clear private presentation and owned images, then publish the new match.
**LIF-9 [next P2b]** On exit: stop accepting commands; request session close (cancellation first, SES-13); wait asynchronously within a measured bound; dispose match then process services; save settings; close. P0 replaced the unguarded async-void form handler with a tracked, guarded async close operation; cleanup/reporting failures cannot escape it and repeated close requests share it. P2a now uses observed retirement for window close; raw work keeps its resources until completion and asynchronous disposal. Closing invalidates the view and stops the lifetime owner before notifications. Installed and preparing candidates are covered, including a construction result arriving after the UI loop stops. This requirement still adds cancellation-first bounded resource release in P2b.
P2a replacement uses `MatchSessionLifetime`: prepare a candidate while preserving the current match on failure, advance the view generation, retire the previous owner before publishing the new match, and reject obsolete candidate results. At most two sessions can be installed/preparing/retired per controller. Another preparation is refused with safe guidance while retired work drains. The process-rooted cleanup registry observes raw operation and disposal failures even without a UI continuation, releases the retired owner on completion, and tolerates reporter failure. Repeated retirement shares one cleanup task. Close does not await cleanup; process teardown can interrupt it. Diagnostic joins are verification/tooling operations, not the window-close path.

P2b bounded-close/process follow-up (2026-11-24): retirement signals ApplicationShutdown or MatchReplacement before joining raw work. Session disposal cancels first, joins its serialized worker, then releases prepared inputs/determinizers. Controller close asynchronously joins cleanup within a 250 ms wait budget; repeated requests await the same completion. Production's process lifetime then stops/joins artwork requests, runs the settings checkpoint, and disposes diagnostics before window close. Services have a separate 250 ms wait budget on a dedicated worker. Explicit timeout retains observed ownership and earns no cooperative-close credit. Original failures are retained through an explicit diagnostic capability; player-facing shutdown status contains only join/failure counts. Persistence remains P6. Healthy and cold/fault/full-process measurements are accepted on the recorded development and physical references; the 2026-11-25 MC-10 review retires LIF-9/SES-13 temporary exceptions. This accepts the current service set and fresh-process fixture; phase-exit/CI review remains separate. See [bounded shutdown evidence](../phase2b-bounded-shutdown.md).

**LIF-10 [now]** Shutdown failure is reported and captured; disposal is idempotent.

## 6. Diagnostics

Three information surfaces:

- **Player diagnostics:** short, localized, safe messages. No stack traces, hidden identities, RNG state or opponent data.
- **Developer inspection:** full state, offers, refusal reasons, pending continuations, RNG position, events, timings. Separate capability and API, off by default, visibly marked while on, read-only (no state editing), and absent from any future remote play by construction.
- **Diagnostic bundle (`.pocketdiag`):** deliberate export. Manifest with schema version, contents, sensitivity and redaction status. Explicit privacy warning before export. Bounded size. Never sent anywhere automatically. Prefer the recording up to the failure (reproducible by replay) over a raw state dump when the engine is faulted (SES-24).

**LIF-11 [next P6]** Diagnostic records carry session ID, revision, safe token form, operation/correlation ID, content and ruleset identity, and stage timings. Display text is never a correlation key.
**LIF-12 [now]** No network telemetry is authorized. Local retention and deletion behaviour are documented before logs are written to disk.
**LIF-13 [next P5]** Developer capability is not reachable through `IMatchSession`'s player-facing surface.

## 7. Instrumentation

**LIF-14 [next P0]** Stage timings are separated: command queue wait, snapshot read, agent decision, engine apply, projection, event projection, UI dispatch, layout/paint, artwork lookup/decode/outstanding bytes, shutdown. Initial P0 instrumentation now separates these timing stages alongside the older coarse buckets; the [initial baseline](../performance-baselines.md) records their scope and sample counts. Live driver application is separated from agent thinking, but MCTS preparation/search and replay reconstruction are not yet decomposed. Schema 2 records caller-owned outstanding bytes and simultaneous reservations. Windows 11 and low-memory Windows 10 measurements are now recorded (MC-12); the measurement exception is retired. The 2026-11-21 reference review disposes the measured watchdog/GDI findings for P0, with production follow-up retained in P2b/P4; earlier failures remain failures.
**LIF-15 [now]** Report p50/p95/p99 where samples allow, separate cold from warm, and record hardware and configuration with every result. A single stage's duration is not proof of a user-visible problem; input-to-update time is the end-to-end measure.
**LIF-16 [next P0]** Instrumentation is switchable and cheap when off. Implemented with optional `OperationMetrics` observers and value-type scopes: disabled scopes allocate nothing and do not read the clock. The session's disabled path directly wraps its existing semaphore wait. Portable tests verify switching, zero scope allocations, and identical recordings with disabled, enabled and throwing observers. In-flight scopes finish on their captured observer; observer failures are counted and cannot escape into play.

## 8. Gates versus reports

Phase 0's [image-memory follow-up](../image-memory-accounting.md) adds disposal-tracked caller bytes, conservative decode/clone reservations, active request counts and simultaneous high-water marks. MCTS preparation/iteration timings are also available from the close spike. Other-machine measurements were reviewed on 2026-11-19; no aggregate image-budget enforcement is implied.

Deterministic quantities (GDI handle growth, total image bytes, hidden-information leaks, architecture rules, test pass) are **gates**. Wall-clock timings are **reports** on hosted CI and become **gates** only on named, stable hardware or as relative regressions against a same-machine baseline.

## 9. Required tests

Startup stage failure behaviours. Working-directory-not-writable. Settings corruption and migration. Settings do not change determinism. Replacement invalidates session, publication, input and artwork work. Shutdown order and bound. Diagnostic manifest accuracy, bound and warning. Player diagnostics contain no hidden state. Developer capability separation.

## 10. Open items

Supported Windows and runtime versions. Data-directory and retention policy. Whether the exe is framework-dependent or self-contained (D5).
