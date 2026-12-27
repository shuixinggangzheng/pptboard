using System.IO;
using System.Text;

namespace PPTBoard.App.Host;

public static class AppLog
{
    private static readonly object LockObj = new();

    public static bool DebugShow { get; set; }

    public static string LogDirectory
    {
        get
        {
            string? overrideDir = Environment.GetEnvironmentVariable("PPTBOARD_LOG_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDir))
                return overrideDir;

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PPTBoard",
                "logs");
        }
    }

    public static string LogPath => Path.Combine(LogDirectory, "app.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        string text = ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", text);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (LockObj)
            {
                Directory.CreateDirectory(LogDirectory);
                string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogPath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Never crash UI for logging failures.
        }
    }
}
