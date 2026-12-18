namespace MaxDesktop;

internal static class Log
{
    private static readonly object Lock = new();
    public static string FilePath { get; internal set; } = Path.Combine(AppConfig.Dir, "log.txt");
    /// <summary>是否记录日常 INFO 日志（默认关闭，配置 VerboseLog=true 时开启）；WARN/ERROR 始终记录。</summary>
    public static bool Verbose { get; set; }
    private const long MaxSize = 1024 * 1024;

    public static void Info(string msg) { if (Verbose) Write("INFO", msg); }
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex == null ? msg : $"{msg}: {ex}");

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > MaxSize)
                {
                    File.Copy(FilePath, FilePath + ".old", true);
                    File.Delete(FilePath);
                }
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch
        {
            // 日志失败不影响主流程
        }
    }
}
