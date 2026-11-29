using DicomFlow.Models;

namespace DicomFlow.Services;

/// <summary>Simple log/audit trail: written to %LocalAppData%\DicomFlow\Logs and raised to the UI.</summary>
public static class AppLog
{
    private static readonly object Sync = new();

    public static event Action<string>? Message;

    public static string LogDir => Path.Combine(AppSettings.DataDir, "Logs");

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    private static void Write(string level, string msg)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {msg}";
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogDir);
                File.AppendAllText(Path.Combine(LogDir, $"DicomFlow_{DateTime.Now:yyyyMMdd}.log"),
                    line + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never break the workflow.
        }
        Message?.Invoke(line);
    }
}
