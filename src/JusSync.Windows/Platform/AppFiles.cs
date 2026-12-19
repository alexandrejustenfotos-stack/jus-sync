using System.IO;

namespace JusSync.Windows.Platform;

internal static class AppFiles
{
    public static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JusSync");
    public static readonly string Settings = Path.Combine(DirectoryPath, "config.json");
    public static readonly string RouteJournal = Path.Combine(DirectoryPath, "rota-windows.json");
    public static readonly string LogPath = Path.Combine(DirectoryPath, "jus-sync.log");
    private static readonly object LogLock = new();
    public static string Version { get; } = typeof(AppFiles).Assembly.GetName().Version?.ToString(3) ?? "desconhecida";

    public static void Error(string operation, Exception exception) =>
        Log($"{operation} · HRESULT 0x{exception.HResult:X8}{Environment.NewLine}{exception}");

    public static void Log(string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(DirectoryPath);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 512_000)
                    File.Move(LogPath, LogPath + ".old", true);
                File.AppendAllText(LogPath, $"[{DateTimeOffset.Now:O}] [v{Version} PID {Environment.ProcessId}] {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
