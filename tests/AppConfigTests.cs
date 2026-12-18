using System;
using System.IO;
using Xunit;

namespace MaxDesktop.Tests;

public class AppConfigTests
{
    [Fact]
    public void Defaults_AreSensible()
    {
        var c = new AppConfig();
        Assert.True(c.Enabled);
        Assert.Equal(FilterMode.Blacklist, c.Mode);
        Assert.Equal(150, c.SettleDelayMs);
        Assert.Equal(UpdateInterval.Day, c.UpdateInterval);
        Assert.False(c.VerboseLog);
        Assert.Equal("", c.InstallDir);
        Assert.Equal("{name}", c.DesktopNameFormat);
        Assert.False(c.IsProcessAllowed("Taskmgr"));
        Assert.True(c.IsProcessAllowed("chrome"));
    }

    [Fact]
    public void Parse_ReadsAllKeys_IgnoringCommentsAndSections()
    {
        var c = AppConfig.Parse(new[]
        {
            "; comment", "# comment", "[section]", "", "garbage line",
            "enabled = false",
            "Mode=whitelist",
            "IncludedProcesses = chrome, Code，notepad.exe; WINWORD",
            "ExcludedProcesses=",
            "HandleWindowsOpenedMaximized=0",
            "SettleDelayMs=250",
            "RestoreOnExit=FALSE",
            "DesktopNameFormat={process} - {title}",
        });

        Assert.False(c.Enabled);
        Assert.Equal(FilterMode.Whitelist, c.Mode);
        Assert.Equal(new[] { "chrome", "Code", "notepad.exe", "WINWORD" }, c.IncludedProcesses);
        Assert.Empty(c.ExcludedProcesses);
        Assert.False(c.HandleWindowsOpenedMaximized);
        Assert.Equal(250, c.SettleDelayMs);
        Assert.False(c.RestoreOnExit);
        Assert.Equal("{process} - {title}", c.DesktopNameFormat);
    }

    [Theory]
    [InlineData("true", false, true)]
    [InlineData("1", false, true)]
    [InlineData("false", true, false)]
    [InlineData("0", true, false)]
    [InlineData("maybe", true, true)]
    [InlineData("maybe", false, false)]
    public void Parse_Bool(string value, bool initial, bool expected)
    {
        var c = AppConfig.Parse(new[] { $"Enabled={initial}", $"Enabled={value}" });
        Assert.Equal(expected, c.Enabled);
    }

    [Fact]
    public void Parse_InvalidValues_KeepDefaults()
    {
        var c = AppConfig.Parse(new[] { "Mode=bogus", "SettleDelayMs=abc", "DesktopNameFormat=" });
        Assert.Equal(FilterMode.Blacklist, c.Mode);
        Assert.Equal(150, c.SettleDelayMs);
        Assert.Equal(UpdateInterval.Day, c.UpdateInterval);
        Assert.False(c.VerboseLog);
        Assert.Equal("", c.InstallDir);
        Assert.Equal("{name}", c.DesktopNameFormat);
    }

    [Fact]
    public void Parse_NegativeDelay_ClampedToZero()
    {
        Assert.Equal(0, AppConfig.Parse(new[] { "SettleDelayMs=-5" }).SettleDelayMs);
    }

    [Theory]
    [InlineData("week", "Week")]
    [InlineData("HOUR", "Hour")]
    [InlineData("off", "Off")]
    [InlineData("5", "Day")]
    [InlineData("bogus", "Day")]
    public void Parse_UpdateInterval(string value, string expected)
    {
        var c = AppConfig.Parse(new[] { $"UpdateInterval={value}" });
        Assert.Equal(expected, c.UpdateInterval.ToString());
    }

    [Theory]
    [InlineData("notepad", true)]
    [InlineData("NOTEPAD", true)]
    [InlineData("chrome", true)]
    [InlineData("code", false)]
    public void Whitelist_MatchesCaseInsensitive_WithOrWithoutExe(string process, bool expected)
    {
        var c = new AppConfig { Mode = FilterMode.Whitelist, IncludedProcesses = ["Notepad.exe", "chrome"] };
        Assert.Equal(expected, c.IsProcessAllowed(process));
    }

    [Fact]
    public void Blacklist_ExcludesListedProcess()
    {
        var c = new AppConfig { ExcludedProcesses = ["foo.EXE"] };
        Assert.False(c.IsProcessAllowed("FOO"));
        Assert.True(c.IsProcessAllowed("bar"));
    }

    [Fact]
    public void ReplacingList_InvalidatesCachedLookup()
    {
        var c = new AppConfig();
        Assert.True(c.IsProcessAllowed("chrome"));
        c.ExcludedProcesses = ["chrome"];
        Assert.False(c.IsProcessAllowed("chrome"));
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.ini");
        try
        {
            var c = new AppConfig
            {
                Enabled = false, Mode = FilterMode.Whitelist, IncludedProcesses = ["a", "b"],
                ExcludedProcesses = ["x"], HandleWindowsOpenedMaximized = false, SettleDelayMs = 42,
                RestoreOnExit = false, UpdateInterval = UpdateInterval.Week,
                VerboseLog = true, InstallDir = @"D:\X", DesktopNameFormat = "{title}",
            };
            c.Save(path);
            var r = AppConfig.Load(path);

            Assert.False(r.Enabled);
            Assert.Equal(FilterMode.Whitelist, r.Mode);
            Assert.Equal(new[] { "a", "b" }, r.IncludedProcesses);
            Assert.Equal(new[] { "x" }, r.ExcludedProcesses);
            Assert.False(r.HandleWindowsOpenedMaximized);
            Assert.Equal(42, r.SettleDelayMs);
            Assert.False(r.RestoreOnExit);
            Assert.Equal(UpdateInterval.Week, r.UpdateInterval);
            Assert.True(r.VerboseLog);
            Assert.Equal(@"D:\X", r.InstallDir);
            Assert.Equal("{title}", r.DesktopNameFormat);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Load_MissingFile_CreatesDefault()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.ini");
        try
        {
            var c = AppConfig.Load(path);
            Assert.True(File.Exists(path));
            Assert.True(c.Enabled);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SaveEnabled_PreservesOtherOnDiskEdits()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.ini");
        try
        {
            new AppConfig { SettleDelayMs = 42, Enabled = true }.Save(path);
            var returned = AppConfig.SaveEnabled(path, false);
            var reloaded = AppConfig.Load(path);

            Assert.False(returned.Enabled);
            Assert.Equal(42, returned.SettleDelayMs);
            Assert.False(reloaded.Enabled);
            Assert.Equal(42, reloaded.SettleDelayMs);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Modify_PreservesOtherOnDiskEdits()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "config.ini");
        try
        {
            new AppConfig { SettleDelayMs = 42, UpdateInterval = UpdateInterval.Day }.Save(path);
            var returned = AppConfig.Modify(path, c => c.UpdateInterval = UpdateInterval.Hour);
            var reloaded = AppConfig.Load(path);

            Assert.Equal(UpdateInterval.Hour, returned.UpdateInterval);
            Assert.Equal(42, returned.SettleDelayMs);
            Assert.Equal(UpdateInterval.Hour, reloaded.UpdateInterval);
            Assert.Equal(42, reloaded.SettleDelayMs);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ReadInstallDir_HasNoSideEffects_AndReadsRecordedPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        var missing = Path.Combine(dir, "config.ini");
        try
        {
            Assert.Null(AppConfig.ReadInstallDir(missing));
            Assert.False(File.Exists(missing));

            Directory.CreateDirectory(dir);
            new AppConfig { InstallDir = "" }.Save(missing);
            Assert.Null(AppConfig.ReadInstallDir(missing));

            new AppConfig { InstallDir = @"D:\X" }.Save(missing);
            Assert.Equal(@"D:\X", AppConfig.ReadInstallDir(missing));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}

public class WindowInfoTests
{
    [Theory]
    [InlineData("{name}", "Google Chrome")]
    [InlineData("{process}", "chrome")]
    [InlineData("{name} - {title}", "Google Chrome - New Tab")]
    [InlineData("  {name}  ", "Google Chrome")]
    public void FormatName_Placeholders(string format, string expected)
    {
        Assert.Equal(expected, WindowInfo.FormatName(format, "Google Chrome", "New Tab", "chrome"));
    }

    [Fact]
    public void FormatName_EmptyResult_FallsBackToProcess()
    {
        Assert.Equal("chrome", WindowInfo.FormatName("{title}", "x", "", "chrome"));
    }

    [Fact]
    public void FormatName_TruncatesLongNames()
    {
        var r = WindowInfo.FormatName("{title}", "x", new string('a', 100), "p");
        Assert.Equal(WindowInfo.MaxNameLength, r.Length);
    }

    [Fact]
    public void BoundedCache_CachesPerKeyCaseInsensitive()
    {
        var cache = new BoundedCache<string, string>(4, StringComparer.OrdinalIgnoreCase);
        int calls = 0;
        string Factory(string k) { calls++; return "v:" + k; }

        Assert.Equal("v:C:\\App.exe", cache.GetOrAdd(@"C:\App.exe", Factory));
        Assert.Equal("v:C:\\App.exe", cache.GetOrAdd(@"c:\app.exe", Factory));
        Assert.Equal(1, calls);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void BoundedCache_ClearsWhenCapacityReached()
    {
        var cache = new BoundedCache<string, int>(2, StringComparer.OrdinalIgnoreCase);
        int calls = 0;
        int Factory(string _) => ++calls;

        Assert.Equal(1, cache.GetOrAdd("a", Factory));
        Assert.Equal(2, cache.GetOrAdd("b", Factory));
        Assert.Equal(3, cache.GetOrAdd("c", Factory));
        Assert.Equal(1, cache.Count);
        Assert.Equal(4, cache.GetOrAdd("a", Factory));
    }
}
