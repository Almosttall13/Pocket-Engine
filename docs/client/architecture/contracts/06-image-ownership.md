# 6. Image Ownership Contract

**Migration scope — 2026-12-04:** D19/D20 and the [cross-platform roadmap](../../roadmap/cross-platform-client-roadmap.md) govern the new Avalonia UI. Existing engine/App/Presentation authority/privacy/token invariants remain. WinForms controls, Bitmap/GDI ownership and UIA evidence below describe the legacy adapter. Apply [the packet's shared contracts](../../../../pocket-engine-client-design-package/docs/index.md) for the new renderer, platform lifecycle, exact fonts and artwork budgets; screen-reader/full-keyboard/announcement obligations are deferred without dropping cancellation, state clarity or semantic test identities.


**Status:** Approved working baseline, 2026-11-17; D6 shared 64 MiB provisional target/degradation policy accepted 2026-11-18; enforcement and reference validation remain
**Owner:** Windows client team
**Related:** Application architecture (1), Presentation (5), Lifecycle (8)

## 1. Purpose

Ownership, lifetime, disposal, caching, sizing and memory accounting for decoded images (`System.Drawing.Bitmap`), so the client has no leaks, use-after-dispose, stale async assignment or retry storms.

## 2. Today's provider (`LocalCardArtwork`)

- Returns **caller-owned clones through owned handles**; the cache keeps its own bitmaps. Disposing a handle releases its outstanding-byte charge exactly once.
- Cache limit is a constant 16 MiB covering the cache only. Cache, outstanding caller images and conservative in-flight pixel reservations now have separate counters and simultaneous high-water marks; an aggregate budget is not yet enforced. See [the accounting report](../image-memory-accounting.md).
- Decoding is serialized by a one-slot semaphore, so concurrency is 1, then `Task.Run`.
- Lookup is a linear scan of a `LinkedList`.
- Failed or missing art falls back to a placeholder image, but there is no negative cache, so a failing key is re-attempted on each request.
- Source files are validated by PNG signature and a 4,000,000-pixel limit before full decode. Keep this.

## 3. Rules

**IMG-1 [now]** Every disposable image has exactly one disposal owner at a time.
**IMG-2 [now]** The provider exposes a cache-owned image only through a counted lease, and neither eviction nor provider shutdown frees an image while any lease on it is outstanding. (Reworded 2026-12-10 for the cross-platform client, whose `ArtworkCache` shares one decoded raster between consumers instead of cloning it per caller. The legacy wording was "never exposes a cache-owned image".)
**IMG-3 [next P4]** Ownership transfer is explicit. `SetOwnedImage(image)` transfers disposal to the control wrapper; if it is rejected as stale, the caller disposes. No API with unstated ownership (`SetImage`).
**IMG-4 [now]** Controls that do not dispose their assigned image (for example `PictureBox`) are wrapped so replacement and disposal dispose the previous image.
**IMG-5 [now]** Control assignment happens on the UI thread. Async completions are validated on the UI thread **immediately before assignment**: surface alive, key and request current (not cancelled). Once view generations exist (SES-16, IMG-6) the generation is checked too. If stale, dispose the image.
**IMG-6 [next P4]** Every request has a surface identity, key and generation. Cancellation is advisory only.
**IMG-7 [next P4]** Fire-and-forget loads observe all exceptions.
**IMG-8 [next P4]** A failed key and size is negatively cached for a bounded time (suggested start: 30 seconds for decode errors, until restart for a missing file); paint never triggers a decode. Missing files and transient I/O are distinguished.
**IMG-9 [next P4]** Requests use device pixels (logical size × current DPI scale), quantized to a small set of buckets. The provider never upscales. A DPI change requests the new bucket and disposes the old image when unused.

## 4. Memory accounting

**IMG-10 [next P4]** The provider exposes counters: cache bytes, outstanding caller-owned bytes, in-flight decode bytes, entry counts, evictions. Outstanding bytes are tracked by a disposal hook on the returned wrapper.
**IMG-11 [next P4]** D6's accepted provisional target is 64 MiB for accounted artwork pixels/reservations, shared across the client instance (live/replay/inspectors and retiring work), with the 16 MiB cache cap inside it. Reserve source/destination/clone capacity atomically before allocation. Do not multiply the allowance per window/provider or increase it automatically on higher-RAM machines. Native codec/graphics and other process memory are measured separately. Current accounting does not enforce this target; reference validation and P4 shared-budget/DPI-bucket tests remain.
**IMG-12 [next P4]** Pressure policy, in order: evict eligible LRU cache entries; let consumers release images through view retention rules; defer, lower detail or placeholder nonessential artwork; reject with an observable budget-unavailable result if needed. Never dispose a consumer's live image, silently exceed the target or report artwork pressure as a match failure. Preserve card names/rules text, accessible decisions and input responsiveness; prioritize visible art over speculative work. Keep the four-million-source-pixel limit and serialized decoder unless separately revised. Graceful artwork degradation is explicitly accepted under D6.
**IMG-13 [next P4]** Replace the linear cache scan with a keyed dictionary plus LRU list only if measurement shows lookup cost matters (G5).

## 5. Lifecycle

**IMG-14 [next P4]** Match replacement, hot-seat hand-off, replay restart/seek and window close cancel outstanding requests and release component-owned images (and, once view generations exist, advance the generation: SES-20). Hand-off clears the previous seat's tiles, inspector, previews and pending completions before the next seat is shown.
**IMG-15 [now]** Provider shutdown cancels queued and cooperative managed decode work, retains any non-preemptible native decode until it finishes, disposes cache entries exactly once after accepted work has stopped, and returns "unavailable" afterwards instead of throwing. Native image codecs are not forcibly aborted.

Scope review, 2026-11-25: IMG-14's comprehensive request cancellation across all surfaces/seek belongs to P4, alongside IMG-6–IMG-13. Existing stale-generation rejection, caller-owned result disposal and private handoff clearing remain current obligations under IMG-5, SES-20 and PRS-16. This correction does not permit a stale image to be assigned while future request-lifecycle work is outstanding.

## 6. Required tests

Provider never returns a cache instance. Transfer disposes exactly once on replace and dispose. Eviction does not invalidate a consumer image. Total bytes stay within budget under a stress run. Repeated inspect/replace shows no GDI-handle or retained-byte growth. Close during decode is safe. Replacement, hand-off and seek cannot apply a stale image (controlled-completion test). Failed load does not retry per paint and exceptions are observed. DPI bucket selection and release.

## 7. Verification backlog status

See [review-status.md](../review-status.md) G1–G6.
