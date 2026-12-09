namespace WindowFocus;

internal static class ScanPolicy
{
    internal const long CacheMilliseconds=1000;

    public static bool NeedsRefresh(bool force,long generation,long cachedGeneration,long now,long scannedAt)
        => force || generation!=cachedGeneration || now-scannedAt>=CacheMilliseconds;
}
