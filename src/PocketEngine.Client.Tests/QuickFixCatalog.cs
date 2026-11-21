namespace PocketEngine.Client.Tests;

// Shared source: both runners use these exact names. No WinForms dependency in the catalog.
internal static class QuickFixCatalog
{
    internal const string Busy = "R4 busy input explains rejection without submitting twice";
    internal const string Close = "R9 asynchronous close failures are reported and the window closes once";
    internal const string Motion = "reduced motion follows system changes until explicitly overridden and can return to system";
    internal const string Errors = "LIF-4 UI and background errors retain correlation details and show safe messages on the UI context";
    internal static IReadOnlyList<string> Names => [Busy, Close, Motion, Errors];
}
