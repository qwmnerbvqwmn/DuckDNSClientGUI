namespace DuckDNSClient;

internal static class AppLogger
{
    private const long MaxLogSizeBytes = 256 * 1024;
    private static readonly object SyncRoot = new();
    private static readonly string LogPath = Path.Combine(ConfigStore.DataDirectory, "DuckDNSClient.log");

    public static void Write(string message)
    {
        try
        {
            lock (SyncRoot)
            {
                Directory.CreateDirectory(ConfigStore.DataDirectory);

                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogSizeBytes)
                {
                    File.WriteAllText(LogPath, string.Empty);
                }

                File.AppendAllText(
                    LogPath,
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never interrupt a background update.
        }
    }
}
