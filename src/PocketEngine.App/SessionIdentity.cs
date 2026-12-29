namespace PocketEngine.App;

/// <summary>Issues the process-local identity of a session, one held at the other end of a connection included.</summary>
public static class SessionIdentity
{
    private static long _last;
    public static SessionId Create()
    {
        while (true)
        {
            long last = Interlocked.Read(ref _last);
            if (last == long.MaxValue) throw new InvalidOperationException("Session identity space exhausted.");
            if (Interlocked.CompareExchange(ref _last, last + 1, last) == last) return new(last + 1);
        }
    }
}
