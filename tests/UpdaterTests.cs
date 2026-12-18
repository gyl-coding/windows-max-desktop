using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using Xunit;

namespace MaxDesktop.Tests;

internal sealed class FakeHttp : IUpdateHttp
{
    public readonly Dictionary<string, Func<string?>> Redirects = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, Func<byte[]>> Files = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<string> Requests = new();

    public string? GetRedirect(string url)
    {
        Requests.Add("HEAD/GET:" + url);
        if (!Redirects.TryGetValue(url, out var f)) throw new WebException("404");
        return f();
    }

    public byte[] Download(string url, int maxBytes)
    {
        Requests.Add("DL:" + url);
        if (!Files.TryGetValue(url, out var f)) throw new WebException("404");
        var data = f();
        if (data.Length > maxBytes) throw new InvalidDataException("too large");
        return data;
    }
}

public class UpdaterTests
{
    private static readonly string RealExePath = typeof(AppConfig).Assembly.Location;
    private static readonly byte[] RealExeBytes = File.ReadAllBytes(RealExePath);
    private static readonly Version RealExeVersion = Updater.Normalize(typeof(AppConfig).Assembly.GetName().Version);
    private static readonly string RealExeTag = "v" + RealExeVersion.ToString(3);

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Theory]
    [InlineData("https://gitee.com/gyl_coding/windows-max-desktop/releases/tag/v0.4.1", "v0.4.1")]
    [InlineData("https://github.com/gyl-coding/windows-max-desktop/releases/tag/v1.2.3", "v1.2.3")]
    [InlineData("/o/r/releases/tag/v1.2.3", "v1.2.3")]
    [InlineData("https://example.com/releases/tag/v1.2.3%2B1?foo=1#bar", "v1.2.3+1")]
    [InlineData(null, null)]
    [InlineData("https://github.com/gyl-coding/windows-max-desktop/releases", null)]
    public void ParseTagFromLocation(string? location, string? expected)
    {
        Assert.Equal(expected, Updater.ParseTagFromLocation(location));
    }

    [Theory]
    [InlineData("v0.4.2", "0.4.2")]
    [InlineData("V1.0", "1.0.0")]
    [InlineData("0.4.1.0", "0.4.1")]
    [InlineData("latest", null)]
    [InlineData("", null)]
    public void ParseVersion(string? tag, string? expected)
    {
        var v = Updater.ParseVersion(tag);
        Assert.Equal(expected, v?.ToString(3));
    }

    [Theory]
    [InlineData("0.4.2", "0.4.1.0", true)]
    [InlineData("0.4.1", "0.4.1.0", false)]
    [InlineData("0.4.0", "0.4.1", false)]
    [InlineData("1.0", "0.9.9", true)]
    public void IsNewer(string remote, string current, bool expected)
    {
        Assert.Equal(expected, Updater.IsNewer(Version.Parse(remote), Version.Parse(current)));
    }

    [Fact]
    public void GiteeUpToDate_DoesNotContactGitHub()
    {
        var dir = NewTempDir();
        try
        {
            var http = new FakeHttp();
            http.Redirects[ReleaseSource.Gitee.LatestUrl] = () => "https://gitee.com/gyl_coding/windows-max-desktop/releases/tag/v0.0.1";
            var u = new Updater(http, ReleaseSource.Default, new Version(0, 0, 1), dir);

            var r = u.CheckAndDownload();

            Assert.Equal(UpdateStatus.UpToDate, r.Status);
            Assert.Equal("Gitee", r.Source);
            Assert.DoesNotContain(http.Requests, req => req.Contains("github.com"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void GiteeCheckFails_FallsBackToGitHub()
    {
        var dir = NewTempDir();
        try
        {
            var http = new FakeHttp();
            http.Redirects[ReleaseSource.Gitee.LatestUrl] = () => throw new WebException("timeout");
            http.Redirects[ReleaseSource.GitHub.LatestUrl] = () => $"https://github.com/gyl-coding/windows-max-desktop/releases/tag/{RealExeTag}";
            http.Files[ReleaseSource.GitHub.DownloadUrl(RealExeTag)] = () => RealExeBytes;

            var u = new Updater(http, ReleaseSource.Default, new Version(0, 0, 1), dir);
            var r = u.CheckAndDownload();

            Assert.Equal(UpdateStatus.Downloaded, r.Status);
            Assert.Equal("GitHub", r.Source);
            Assert.Equal(RealExeVersion, r.Version);
            Assert.Equal(Path.Combine(dir, UpdateApplier.NewFileName), r.File);
            Assert.True(File.Exists(r.File!));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void GiteeDownloadInvalid_FallsBackToGitHub()
    {
        var dir = NewTempDir();
        try
        {
            var http = new FakeHttp();
            http.Redirects[ReleaseSource.Gitee.LatestUrl] = () => $"https://gitee.com/gyl_coding/windows-max-desktop/releases/tag/{RealExeTag}";
            http.Files[ReleaseSource.Gitee.DownloadUrl(RealExeTag)] = () => new byte[20 * 1024];
            http.Redirects[ReleaseSource.GitHub.LatestUrl] = () => $"https://github.com/gyl-coding/windows-max-desktop/releases/tag/{RealExeTag}";
            http.Files[ReleaseSource.GitHub.DownloadUrl(RealExeTag)] = () => RealExeBytes;

            var u = new Updater(http, ReleaseSource.Default, new Version(0, 0, 1), dir);
            var r = u.CheckAndDownload();

            Assert.Equal(UpdateStatus.Downloaded, r.Status);
            Assert.Equal("GitHub", r.Source);
            Assert.True(File.Exists(r.File!));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AllSourcesFail_ReturnsFailed_AndLeavesNoFile()
    {
        var dir = NewTempDir();
        try
        {
            var http = new FakeHttp();
            var u = new Updater(http, ReleaseSource.Default, new Version(0, 0, 1), dir);

            var r = u.CheckAndDownload();

            Assert.Equal(UpdateStatus.Failed, r.Status);
            Assert.Contains("Gitee", r.Error);
            Assert.Contains("GitHub", r.Error);
            Assert.False(File.Exists(Path.Combine(dir, UpdateApplier.NewFileName)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Validate_RejectsTooSmall_WrongVersion_AndWrongAssemblyName()
    {
        var dir = NewTempDir();
        try
        {
            var tiny = Path.Combine(dir, "tiny.exe");
            File.WriteAllBytes(tiny, new byte[100]);
            Assert.Throws<InvalidDataException>(() => Updater.Validate(tiny, RealExeVersion));

            var wrongVer = new Version(RealExeVersion.Major, RealExeVersion.Minor, RealExeVersion.Build + 1);
            Assert.Throws<InvalidDataException>(() => Updater.Validate(RealExePath, wrongVer));

            var testDll = typeof(UpdaterTests).Assembly.Location;
            var testVer = Updater.Normalize(typeof(UpdaterTests).Assembly.GetName().Version);
            Assert.Throws<InvalidDataException>(() => Updater.Validate(testDll, testVer));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void UpdateApplier_Swap_ReplacesAndKeepsOld()
    {
        var dir = NewTempDir();
        try
        {
            var exe = Path.Combine(dir, "MaxDesktop.exe");
            var newExe = Path.Combine(dir, UpdateApplier.NewFileName);
            var oldExe = Path.Combine(dir, UpdateApplier.OldFileName);
            File.WriteAllText(exe, "old");
            File.WriteAllText(newExe, "new");
            File.WriteAllText(oldExe, "stale");

            var returned = UpdateApplier.Swap(exe, newExe);

            Assert.EndsWith(UpdateApplier.OldFileName, returned);
            Assert.Equal("new", File.ReadAllText(exe));
            Assert.Equal("old", File.ReadAllText(oldExe));
            Assert.False(File.Exists(newExe));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void UpdateApplier_Swap_RollsBackWhenNewMissing()
    {
        var dir = NewTempDir();
        try
        {
            var exe = Path.Combine(dir, "MaxDesktop.exe");
            var missing = Path.Combine(dir, UpdateApplier.NewFileName);
            var oldExe = Path.Combine(dir, UpdateApplier.OldFileName);
            File.WriteAllText(exe, "old");

            Assert.Throws<FileNotFoundException>(() => UpdateApplier.Swap(exe, missing));
            Assert.Equal("old", File.ReadAllText(exe));
            Assert.False(File.Exists(oldExe));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void UpdateSchedule_NextDelay()
    {
        var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        Assert.Null(UpdateSchedule.NextDelay(UpdateInterval.Off, null, now, startup: true));
        Assert.Equal(TimeSpan.FromMinutes(1), UpdateSchedule.NextDelay(UpdateInterval.Day, null, now, startup: true));
        Assert.Equal(TimeSpan.FromSeconds(1), UpdateSchedule.NextDelay(UpdateInterval.Day, null, now, startup: false));
        Assert.Equal(TimeSpan.FromMinutes(30), UpdateSchedule.NextDelay(UpdateInterval.Hour, now.AddMinutes(-30), now, startup: false));
        Assert.Equal(TimeSpan.FromMinutes(1), UpdateSchedule.NextDelay(UpdateInterval.Day, now.AddDays(-2), now, startup: true));
        Assert.Equal(TimeSpan.FromDays(7) - TimeSpan.FromHours(1), UpdateSchedule.NextDelay(UpdateInterval.Week, now.AddHours(-1), now, startup: false));
        Assert.Equal(TimeSpan.FromDays(1), UpdateSchedule.NextDelay(UpdateInterval.Day, now.AddDays(3), now, startup: false));
        Assert.True(UpdateSchedule.Period(UpdateInterval.Week)!.Value.TotalMilliseconds <= int.MaxValue);
    }
}
