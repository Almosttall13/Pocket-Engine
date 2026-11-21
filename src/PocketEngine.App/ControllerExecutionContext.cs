namespace PocketEngine.App;

/// <summary>
/// Binds a controller to a serialized, thread-affine host context. Capture on the
/// owner thread: a UI context in the client, or an explicit single-thread context
/// in a portable host. The host must keep pumping until controller close completes.
/// A plain SynchronizationContext posts to the thread pool and is rejected.
/// </summary>
public sealed class ControllerExecutionContext
{
    private readonly SynchronizationContext _context;
    private readonly int _threadId;

    private ControllerExecutionContext(SynchronizationContext context)
    {
        _context = context;
        _threadId = Environment.CurrentManagedThreadId;
    }

    public static ControllerExecutionContext CaptureCurrent()
    {
        var context = SynchronizationContext.Current;
        if (context == null || context.GetType() == typeof(SynchronizationContext))
            throw new InvalidOperationException("Create the controller on an explicit serialized, thread-affine synchronization context.");
        return new(context);
    }

    public bool IsCurrent => Environment.CurrentManagedThreadId == _threadId
        && ReferenceEquals(SynchronizationContext.Current, _context);

    public void VerifyAccess()
    {
        if (!IsCurrent) throw new InvalidOperationException("The controller's host context must dispatch on its captured owner thread and context.");
    }

    public Task InvokeAsync(Func<Task> operation) => InvokeAsync(async () => { await operation(); return true; });

    /// <summary>Also supports reading controller state on its owner context from another thread.</summary>
    public Task<T> InvokeAsync<T>(Func<Task<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (IsCurrent) return ExecuteAsync();
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try { _context.Post(_ => { _ = DispatchAsync(); }, null); }
        catch (Exception error) { completion.TrySetException(error); }
        return completion.Task;

        async Task<T> ExecuteAsync()
        {
            VerifyAccess();
            T result = await operation();
            VerifyAccess();
            return result;
        }
        async Task DispatchAsync()
        {
            try { completion.TrySetResult(await ExecuteAsync()); }
            catch (Exception error) { completion.TrySetException(error); }
        }
    }
}
