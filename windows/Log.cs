namespace TraderDashBridge;

/// <summary>
/// Ring-buffer log shown live in the status window. Keeps the last 200 lines.
/// </summary>
public static class Log
{
    private const int MaxLines = 200;
    private static readonly List<string> Buffer = new();
    private static readonly object Sync = new();

    public static void Info(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss}  {message}";
        lock (Sync)
        {
            Buffer.Add(line);
            while (Buffer.Count > MaxLines) Buffer.RemoveAt(0);
        }
    }

    /// <summary>CRLF-joined so the WinForms TextBox renders each entry on its own line.</summary>
    public static string Text
    {
        get { lock (Sync) return string.Join("\r\n", Buffer); }
    }
}
