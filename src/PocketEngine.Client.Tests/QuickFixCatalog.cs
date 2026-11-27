namespace PocketEngine.Client.Tests;

// Shared source: both runners use these exact names. No WinForms dependency in the catalog.
internal static class QuickFixCatalog
{
    internal const string Busy = "R4 busy input explains rejection without submitting twice";
    internal const string Close = "R9 asynchronous close failures are reported and the window closes once";
    internal const string Motion = "reduced motion follows system changes until explicitly overridden and can return to system";
    internal const string Errors = "LIF-4 UI and background errors retain correlation details and show safe messages on the UI context";
    internal const string Artwork = "IMG-1 IMG-2 IMG-4 IMG-5 IMG-15 image owners, detached clones, stale UI assignment and cancellable provider retirement";
    internal const string Handoff = "PRS-16 handoff clears private controls, accessibility, inspector and pending previews before reveal";
    internal const string MissingArt = "LIF-3 optional missing or damaged artwork keeps rules and text usable";
    internal const string Unsupported = "INT-15 OFR-14 unknown or malformed choice schemas yield no speculative response and remain inspectable";
    internal const string Preferences = "LIF-6 motion, inspector and history preferences preserve saved match and RNG state";
    internal const string FieldFeedback = "INT-7 affected opening and choice fields show typed incomplete/illegal feedback, preserve drafts and clear on correction, cancellation, acceptance and handoff";
    internal static IReadOnlyList<string> Names => [Busy, Close, Motion, Errors, Artwork, Handoff, MissingArt, Unsupported, Preferences, FieldFeedback];
}
