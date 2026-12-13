namespace PocketEngine.Client.Core;

/// <summary>
/// Where the client core reports startup markers. Core does not write them itself, so it needs no host or console: the app passes its
/// startup trace, and checks pass nothing (or a recorder). Diagnostics only: nothing here changes admission or starts a match.
/// </summary>
public interface IClientDiagnostics
{
    /// <summary>A named moment, such as "start-requested".</summary>
    void Mark(string milestone);
    /// <summary>How long a named stage took, such as "session.start".</summary>
    void Stage(string stage, double milliseconds);
}

/// <summary>Diagnostics sinks the core provides.</summary>
public static class ClientDiagnostics
{
    /// <summary>Reports nothing.</summary>
    public static IClientDiagnostics None { get; } = new Silent();
    private sealed class Silent : IClientDiagnostics
    {
        public void Mark(string milestone) { }
        public void Stage(string stage, double milliseconds) { }
    }
}
