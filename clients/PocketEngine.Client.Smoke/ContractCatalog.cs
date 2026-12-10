namespace PocketEngine.Client.Smoke;

// Shared source: the client smoke checks print these exact names when their assertions pass, and the portable coverage check
// (src/PocketEngine.Tests, linked) credits the requirement IDs they start with. No Avalonia dependency in this file.
internal static class ContractCatalog
{
    internal const string ArtworkOwner = "IMG-1 every decoded raster has one disposal owner and each lease releases its charge exactly once";
    internal const string ArtworkLeases = "IMG-2 consumers reach cache rasters only through counted leases that survive eviction and provider shutdown";
    internal const string ArtworkControl = "IMG-4 the artwork control releases its previous lease on replacement and detach, and no shipping control holds an unowned bitmap";
    internal const string ArtworkStale = "IMG-5 artwork completions are checked on the UI thread just before assignment and stale results are released unassigned";
    internal const string ArtworkShutdown = "IMG-15 provider shutdown retires queued work, keeps the running decode until it ends, frees the cache once and answers Retired afterwards";
    internal const string MissingArt = "LIF-3 missing or damaged artwork leaves card names, rules text and offered actions usable";
    internal const string Unsupported = "INT-15 OFR-14 unknown or malformed choices are stated, never drafted or submitted, and leave the board inspectable";
    internal const string Errors = "LIF-4 UI, task and table failures keep a reference and full details in memory and show a safe notice on the UI thread";
    internal static IReadOnlyList<string> Names => [ArtworkOwner, ArtworkLeases, ArtworkControl, ArtworkStale, ArtworkShutdown, MissingArt, Unsupported, Errors];
}
