namespace TotalWarModTool.Updates;

/// <summary>Repeats a file operation that a virus scanner or a search index may block for a moment.</summary>
internal static class FileRetry
{
    private static readonly TimeSpan DefaultPause = TimeSpan.FromMilliseconds(500);

    /// <summary>Passes on the error of the last attempt.</summary>
    public static void Run(Action action, int attempts = 10, TimeSpan? pause = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < attempts)
            {
                Thread.Sleep(pause ?? DefaultPause);
            }
        }
    }
}
