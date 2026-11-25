namespace PocketEngine.App;

internal static class SessionIdentity
{
    private static long _last;
    internal static SessionId Create()
    {
        while (true)
        {
            long last = Interlocked.Read(ref _last);
            if (last == long.MaxValue) throw new InvalidOperationException("Session identity space exhausted.");
            if (Interlocked.CompareExchange(ref _last, last + 1, last) == last) return new(last + 1);
        }
    }
}
