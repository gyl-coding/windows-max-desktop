using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;

namespace MaxDesktop;

internal enum UpdateInterval { Off, Hour, Day, Week }

internal enum UpdateStatus { UpToDate, Downloaded, Failed }

internal sealed class UpdateResult(UpdateStatus status, Version? version = null, string? source = null, string? file = null, string? error = null)
{
    public readonly UpdateStatus Status = status;
    public readonly Version? Version = version;
    public readonly string? Source = source;
    public readonly string? File = file;
    public readonly string? Error = error;
}

/// <summary>发布源：通过 /releases/latest 的 302 跳转拿到最新 tag，不调用 API（无频率限制、无需解析 JSON）。</summary>
internal sealed class ReleaseSource(string name, string baseUrl)
{
    public readonly string Name = name;
    public readonly string BaseUrl = baseUrl;

    public string LatestUrl => BaseUrl + "/releases/latest";
    public string DownloadUrl(string tag) => $"{BaseUrl}/releases/download/{Uri.EscapeDataString(tag)}/MaxDesktop.exe";

    public static readonly ReleaseSource Gitee = new("Gitee", "https://gitee.com/gyl_coding/windows-max-desktop");
    public static readonly ReleaseSource GitHub = new("GitHub", "https://github.com/gyl-coding/windows-max-desktop");
    public static readonly ReleaseSource[] Default = [Gitee, GitHub]; // 先 Gitee，失败再 GitHub
}

internal interface IUpdateHttp
{
    /// <summary>GET url，不跟随跳转，返回 Location 头（没有返回 null）。</summary>
    string? GetRedirect(string url);
    /// <summary>下载（跟随跳转）全部内容，超过 maxBytes 抛异常。</summary>
    byte[] Download(string url, int maxBytes);
}

internal sealed class WebUpdateHttp : IUpdateHttp
{
    static WebUpdateHttp()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
    }

    private static HttpWebRequest CreateRequest(string url, bool allowRedirect)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "GET";
        req.AllowAutoRedirect = allowRedirect;
        req.Timeout = 20000;
        req.ReadWriteTimeout = 20000;
        req.UserAgent = "MaxDesktop/" + Updater.CurrentVersionText;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        return req;
    }

    public string? GetRedirect(string url)
    {
        var req = CreateRequest(url, allowRedirect: false);
        try
        {
            using var resp = (HttpWebResponse)req.GetResponse();
            return resp.Headers[HttpResponseHeader.Location];
        }
        catch (WebException ex) when (ex.Response is HttpWebResponse r && (int)r.StatusCode is >= 300 and < 400)
        {
            using (r) return r.Headers[HttpResponseHeader.Location];
        }
    }

    public byte[] Download(string url, int maxBytes)
    {
        var req = CreateRequest(url, allowRedirect: true);
        using var resp = (HttpWebResponse)req.GetResponse();
        if (resp.ContentLength > maxBytes)
            throw new InvalidDataException($"安装包体积异常（{resp.ContentLength} 字节）");
        using var stream = resp.GetResponseStream() ?? throw new InvalidDataException("响应体为空");
        using var ms = new MemoryStream(resp.ContentLength > 0 ? (int)resp.ContentLength : 81920);
        var buf = new byte[81920];
        int total = 0, read;
        while ((read = stream.Read(buf, 0, buf.Length)) > 0)
        {
            total += read;
            if (total > maxBytes) throw new InvalidDataException($"安装包超过上限（{maxBytes} 字节）");
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }
}

internal sealed class Updater(IUpdateHttp http, IReadOnlyList<ReleaseSource> sources, Version current, string downloadDir)
{
    private const int MinBytes = 16 * 1024;
    private const int MaxBytes = 8 * 1024 * 1024;
    private static readonly Regex TagRegex = new(@"/releases/tag/([^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly Version CurrentVersion = Normalize(typeof(Updater).Assembly.GetName().Version);
    public static string CurrentVersionText => CurrentVersion.ToString(3);

    public UpdateResult CheckAndDownload()
    {
        var errors = new List<string>(sources.Count);
        foreach (var src in sources)
        {
            try
            {
                var tag = ParseTagFromLocation(http.GetRedirect(src.LatestUrl))
                    ?? throw new InvalidDataException("无法解析最新版本号");
                var remote = ParseVersion(tag)
                    ?? throw new InvalidDataException($"无法解析版本号：{tag}");
                if (!IsNewer(remote, current))
                    return new UpdateResult(UpdateStatus.UpToDate, remote, src.Name);

                Directory.CreateDirectory(downloadDir);
                var path = Path.Combine(downloadDir, UpdateApplier.NewFileName);
                File.WriteAllBytes(path, http.Download(src.DownloadUrl(tag), MaxBytes));
                try
                {
                    Validate(path, remote);
                }
                catch
                {
                    try { File.Delete(path); } catch { /* 忽略 */ }
                    throw;
                }
                return new UpdateResult(UpdateStatus.Downloaded, remote, src.Name, path);
            }
            catch (Exception ex)
            {
                var msg = $"{src.Name}: {ex.Message}";
                errors.Add(msg);
                Log.Warn($"检查/下载更新失败（{msg}）");
            }
        }
        return new UpdateResult(UpdateStatus.Failed, error: string.Join("；", errors));
    }

    internal static string? ParseTagFromLocation(string? location)
    {
        if (string.IsNullOrWhiteSpace(location)) return null;
        var m = TagRegex.Match(location);
        return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
    }

    internal static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var s = tag!.Trim();
        if (s.Length > 0 && s[0] is 'v' or 'V') s = s.Substring(1);
        return Version.TryParse(s, out var v) ? Normalize(v) : null;
    }

    internal static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    internal static bool IsNewer(Version remote, Version current) => Normalize(remote) > Normalize(current);

    internal static void Validate(string path, Version expected)
    {
        var len = new FileInfo(path).Length;
        if (len < MinBytes) throw new InvalidDataException($"下载的文件过小（{len} 字节）");
        var asm = AssemblyName.GetAssemblyName(path);
        if (!string.Equals(asm.Name, "MaxDesktop", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"程序名不匹配：{asm.Name}");
        var actual = Normalize(asm.Version);
        if (actual != Normalize(expected))
            throw new InvalidDataException($"版本号不匹配：期望 {Normalize(expected).ToString(3)}，实际 {actual.ToString(3)}");
    }
}

internal static class UpdateApplier
{
    public const string NewFileName = "MaxDesktop.new.exe";
    public const string OldFileName = "MaxDesktop.old.exe"; // 以 .exe 结尾，新进程用现有的 --cleanup 逻辑删除它

    /// <summary>运行中的 exe 不能覆盖但可以改名：先把自己改名为 .old.exe，再把新文件改成正式名；失败回滚。返回旧文件路径。</summary>
    public static string Swap(string exePath, string newPath)
    {
        var old = Path.Combine(Path.GetDirectoryName(exePath)!, OldFileName);
        if (File.Exists(old)) File.Delete(old);
        File.Move(exePath, old);
        try
        {
            File.Move(newPath, exePath);
        }
        catch
        {
            File.Move(old, exePath);
            throw;
        }
        return old;
    }
}

internal static class UpdateSchedule
{
    public static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(1); // 开机后稍等再查，不拖慢启动
    public static readonly TimeSpan RetryDelay = TimeSpan.FromHours(1);     // 检查失败后的重试间隔（不超过周期）

    public static TimeSpan? Period(UpdateInterval i) => i switch
    {
        UpdateInterval.Hour => TimeSpan.FromHours(1),
        UpdateInterval.Day => TimeSpan.FromDays(1),
        UpdateInterval.Week => TimeSpan.FromDays(7),
        _ => null,
    };

    /// <summary>距下次检查的等待时间；关闭返回 null。已到期/从未检查：启动阶段等 StartupDelay，否则 1 秒后；系统时间被调回导致等待超过一个周期时按一个周期算。</summary>
    public static TimeSpan? NextDelay(UpdateInterval interval, DateTime? lastUtc, DateTime nowUtc, bool startup)
    {
        var p = Period(interval);
        if (p == null) return null;
        var delay = (lastUtc ?? nowUtc) + (lastUtc.HasValue ? p.Value : TimeSpan.Zero) - nowUtc;
        var min = startup ? StartupDelay : TimeSpan.FromSeconds(1);
        if (delay < min) delay = min;
        if (delay > p.Value) delay = p.Value;
        return delay;
    }
}
