# Image-memory accounting

Status: ownership accounting and initial Tier A measurements complete, 2026-11-17; D6 target/policy accepted 2026-11-18. Owner: Codex (engineering/verification); User (product acceptance). The cache cap remains 16 MiB. The accepted provisional aggregate target is 64 MiB; it is not yet enforced.

## Ownership and counters

`ICardArtwork` now returns `OwnedArtwork` handles. Each handle owns a caller bitmap and releases its ledger charge exactly once on disposal. Its `Bitmap` property is borrowed for rendering and must not be disposed separately. Tiles retain handles; preview/status/enlarged-image wrappers retain the handle alongside the PictureBox's borrowed image. Replacement, stale completion and control disposal release the handle. Cache entries remain separate bitmaps.

The small ledger is independent of the provider: a surviving handle retains the ledger, not the disposed provider and cache. Provider disposal releases cache entries but does not erase caller or active-work charges. Outstanding means ownership not yet explicitly released; it is not a count inferred from managed GC or GDI handles.

Provider `Dispose` remains synchronous and does not join active requests; nonzero caller/in-flight counters after it returns are intentional until their real owners finish. Profile verification explicitly drains requests and UI completions before asserting a zero endpoint.

`MemoryUsage` exposes cache bytes/entries, outstanding caller bytes/images, in-flight reserved bytes, active requests/decodes, queued requests, LRU evictions and high-water marks. `PeakTotalBytes` is the maximum simultaneous sum, not the sum of independently observed category peaks. Complete-request counts span queueing, scheduling, header reads, decode/clone and fallback, so a gap between decoder stages cannot masquerade as drained work.

Optional byte series use the existing `OperationMetrics` observer. Counters remain available with timing disabled; disabled diagnostics do not read the clock. Diagnostic sink failures cannot change image delivery or release accounting.

## What a byte means

| Category | Accounting |
|---|---|
| Cached output and caller bitmap | Exact 32bpp pixel payload: width × height × 4; output rows are already four-byte aligned |
| Native PNG source decode | Reserve width × height × 8 **before** allocation, allowing 16-bit RGBA source pixels |
| Scaled decode destination | Reserve width × height × 4 before allocation; retain that charge until transfer or disposal |
| Caller clone | Reserve its 32bpp payload before cloning, then atomically transfer the charge to caller ownership |
| Waiting/scheduled requests | Counted as work; no pixel payload before allocation is reserved |

The source reservation ends after the source image/graphics are disposed. The destination transfers from in-flight to cache/caller accounting without double charging. LRU entries are evicted before allocating a miss's caller clone. Cancellation, invalid/missing sources, failed decode/fallback/clone and provider-close races unwind their reservations.

This is **pixel payload plus conservative reservations**, not exact native image-memory consumption. Codec scratch buffers, palettes/metadata, GDI+/Graphics objects, managed wrappers, compressed files, UI backbuffers and runtime overhead are outside this ledger. Process private bytes and GDI counts are reported separately. The existing four-million-source-pixel check and serialized decoder remain; the source reservation alone can reach 32,000,000 bytes, plus a 16,000,000-byte destination (**45.78 MiB combined**) at the maximum accepted dimensions.

## Measurement and reproduction

Focused Windows checks run in ordinary Windows CI and can be selected explicitly:

```powershell
dotnet run --no-build -c Release --project src/PocketEngine.Client.Tests -- --image-memory-checks
```

The six checks cover separate cache/caller payloads, repeated handle disposal, eviction with retained images, provider shutdown with outstanding handles, a held decode/queued cancellation/close race, injected clone/decode/fallback failures, throwing diagnostics, stale preview release and maximum/oversized source handling.

The existing `--battlefield-profile` now emits schema 2 JSON with `ArtworkMemory` snapshots/high-water marks. It covers cold/warm cache, all manifest images, a deliberate 24-copy full-size retention scenario, a crowded hand/repeated enlarged inspectors and complete Human/Heuristic/MCTS save/resume/replay workflows. Completed workflow windows must reach zero outstanding images, in-flight bytes and active/queued requests; provider disposal must then bring total accounted bytes to zero. This is stronger than an endpoint private-memory or GDI check alone.

Use the environment setup in [performance-baselines.md](performance-baselines.md), setting `POCKET_PROFILE_OUTPUT` to `TestResults/image-memory/tier-a.json`. Clear profile variables afterwards. Profiling mode has a **60-second workflow watchdog**; normal Windows checks retain their 10-second watchdog. An initial profile hit that normal watchdog during a multi-decision MCTS command and is retained locally as `initial-incomplete-profile.*`; it is not a complete workflow pass. Raw evidence stays local under `TestResults/image-memory/`.

## Initial Tier A results

Windows 10 build 19045, Intel Core i5-6600K, .NET 8.0.30, 23.95 GiB reported physical RAM, two logical CPUs/affinity `0x3`, 1920×1080 at 96 DPI (100%), PerMonitorV2. Metadata includes manifest/card/rules/deck hashes and seeds. Current PNG artwork and fixed request sizes are covered; this is not a higher-DPI or 4 GiB-machine run.

| Workload | Peak simultaneous accounted MiB | Peak caller-owned MiB |
|---|---:|---:|
| Eight images, cold/warm cache | 9.02 | 0.90 |
| All 60 manifest images, sequential loads | 18.05 | 0.90 |
| 24 full-size caller copies deliberately retained | 38.80 | 21.66 |
| Crowded hand and repeated enlarged inspectors | 10.59 | 2.33 |
| Human play/save/resume/replay | 5.63 | 1.66 |
| Heuristic play/save/resume/replay | 4.61 | 1.27 |
| MCTS play/save/resume/replay | 4.86 | 1.27 |

High-water marks accumulate per provider; the cold/warm entries share one provider. Independent category peaks are not additive. The cache reached **15.34 MiB / 17 entries**, evicting 43 entries after the sequential set and 67 after retained-copy stress. The stress endpoint held **21.66 MiB** in callers in addition to the cache; releasing those handles returned caller bytes to zero.

Every completed window workflow returned **outstanding/in-flight bytes and active/queued requests to zero**. Provider disposal then returned the remaining cache bytes to zero. Ten further enlarged inspectors kept GDI handles stable (**42 → 42**). Retaining 24 full-size images kept GDI counts at **3 → 3** despite their 21.66 MiB of caller pixel payload, demonstrating why GDI counts alone cannot establish image ownership/memory.

Sampled process private memory peaked at **54.08 MiB**; peak GDI count was **74**, with **zero diagnostic observer failures**. These are reports for this workload, not an aggregate pixel budget or an exact native-memory bound. The separate maximum-source check reserves 45.78 MiB even before other live images are considered; that synthetic source is not included in the profile's process peak.

## Accepted D6 target and remaining work

On 2026-11-18 the user accepted a **64 MiB provisional target for accounted pixels/reservations**, shared across the client instance, retaining the **16 MiB cache cap inside it**. This gives about 25 MiB over the measured 38.80 MiB retention peak, while allowing the largest source reservation when enough existing cache/caller bytes can be released or deferred. It is not a larger cache or an exact native-memory bound. It cannot admit every combination of maximum-size source and arbitrarily retained caller copies; admission must check the full reservation before allocation. Start with the same target across machines rather than increasing it automatically on higher-RAM hardware.

Enforcement remains IMG-11/IMG-12 work: before reserving new bytes, evict eligible cache entries; let consumers release images they no longer retain; defer or reduce detail for nonessential previews, use text placeholders or return an observable budget-unavailable result if held caller bytes leave insufficient room. Never dispose a caller-owned bitmap to meet the budget or silently oversubscribe it. The user explicitly accepts graceful artwork degradation: preserve card names/rules text, accessible decisions and input responsiveness, prioritize visible art over speculative work, and treat artwork pressure as a presentation limitation rather than an engine/match failure. Keep the four-million-pixel source limit and serialized decoder. Repeated callers can currently hold arbitrarily many handles: accounting exposes that behavior but does not cap it.

The product target/policy is now accepted provisionally. Reference/DPI results still inform P0 validation and any needed product revision. P4 implements shared reservations and proves pressure/cancellation/cleanup; future device-pixel buckets need their own budget tests because current requests use fixed sizes. Native/runtime headroom remains a process-level measurement. The returned reference results now include the four-GiB-class Windows 10 machine and Windows 11 comparison: ten completed profiles peak at 38.80 MiB accounted pixels/reservations with zero ownership endpoints. Retain the provisional target. The 2026-11-21 reference follow-up reproduces collection-sensitive mixed-DPI GDI growth with collectible dialogs and plateauing post-collection counts, and an 18.86-second low-memory MCTS End turn wait. P0 investigations are complete; Codex retains natural-cleanup/native-pressure tests in P4 and AI responsiveness/cancellation work in P2b. Zero ledger bytes do not prove native-resource cleanup. LIF-14 is retired and P0 engineering exit recorded; no complete P4 contract or enforced bound is claimed. See [reference results](performance-baselines.md#returned-reference-results--reviewed-2026-11-19).

## Validation

The six focused Windows accounting checks passed. The complete profiling run passed all scenarios and Human/Heuristic/MCTS save/resume/replay, with explicit zero-ownership endpoints. The normal full Windows workflow suite passed with its original 10-second watchdog. Release Windows-test and solution builds passed with zero warnings/errors. Local evidence is under `TestResults/image-memory/`; the initial incomplete profile is retained separately and receives no complete-workflow credit.
