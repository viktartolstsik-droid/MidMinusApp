namespace Ingestor;

internal static class WeakAppCallContext
{
    private static readonly AsyncLocal<CallState?> Current = new();

    public static void Begin() => Current.Value = new CallState();

    public static int RetryCount => Current.Value?.RetryCount ?? 0;

    public static void RecordRetry() => Current.Value?.Increment();

    private sealed class CallState
    {
        private int _retries;

        public int RetryCount => Volatile.Read(ref _retries);

        public void Increment() => Interlocked.Increment(ref _retries);
    }
}
