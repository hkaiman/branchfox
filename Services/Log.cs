using System.IO;

namespace BranchFox.Services;

public static class Log
{
    private static readonly object Gate = new();
    private static readonly string LogDir = Path.Combine(AppPaths.SettingsDir, "logs");
    private static readonly string LogFile = Path.Combine(LogDir, "branchfox.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string context, Exception ex) => Write("ERROR", $"{context}: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDir);
                try
                {
                    var info = new FileInfo(LogFile);
                    if (info.Exists && info.Length > 2 * 1024 * 1024)
                    {
                        var old = LogFile + ".old";
                        if (File.Exists(old))
                            File.Delete(old);
                        File.Move(LogFile, old);
                    }
                }
                catch
                {
                }

                File.AppendAllText(LogFile, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
        }
    }
}
