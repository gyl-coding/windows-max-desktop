using System;
using System.IO;
using Xunit;

namespace MaxDesktop.Tests;

public class InstallerTests
{
    [Theory]
    [InlineData(@"C:\Apps\MaxDesktop", @"c:\apps\maxdesktop\", true)]
    [InlineData(@"C:\Apps\MaxDesktop", @"C:\Apps\MaxDesktop2", false)]
    [InlineData(@"C:\Apps\.\MaxDesktop", @"C:\Apps\MaxDesktop", true)]
    public void SamePath(string a, string b, bool expected) => Assert.Equal(expected, Installer.SamePath(a, b));

    [Theory]
    [InlineData("\"E:\\安装包\\MaxDesktop.exe\"", @"E:\安装包\MaxDesktop.exe")]
    [InlineData("\"C:\\a b\\MaxDesktop.exe\" --x", @"C:\a b\MaxDesktop.exe")]
    [InlineData(@"C:\a\MaxDesktop.exe --x", @"C:\a\MaxDesktop.exe")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseRunValue(string? value, string? expected) => Assert.Equal(expected, Installer.ParseRunValue(value));

    [Fact]
    public void ChooseDefaultDir_Priority()
    {
        var existing = Path.GetTempPath().TrimEnd('\\');
        var missing = Path.Combine(existing, Guid.NewGuid().ToString("N"));

        Assert.Equal(existing, Installer.ChooseDefaultDir(existing, null, "fb"));
        Assert.Equal(existing, Installer.ChooseDefaultDir(missing, Path.Combine(existing, "MaxDesktop.exe"), "fb"));
        Assert.Equal("fb", Installer.ChooseDefaultDir(missing, Path.Combine(missing, "MaxDesktop.exe"), "fb"));
        Assert.Equal("fb", Installer.ChooseDefaultDir(null, null, "fb"));
    }

    [Fact]
    public void MigrateConfig_CopiesFromPreferredSource_OnlyWhenTargetMissing()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        string legacy = Path.Combine(root, "legacy"), current = Path.Combine(root, "current"), target = Path.Combine(root, "target");
        try
        {
            foreach (var d in new[] { legacy, current, target }) Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(legacy, AppConfig.FileName), "legacy");
            File.WriteAllText(Path.Combine(current, AppConfig.FileName), "current");

            Installer.MigrateConfig(target, legacy, current);
            Assert.Equal("current", File.ReadAllText(Path.Combine(target, AppConfig.FileName)));

            File.WriteAllText(Path.Combine(target, AppConfig.FileName), "mine");
            Installer.MigrateConfig(target, legacy, current);
            Assert.Equal("mine", File.ReadAllText(Path.Combine(target, AppConfig.FileName)));

            var target2 = Path.Combine(root, "target2");
            Directory.CreateDirectory(target2);
            Installer.MigrateConfig(target2, legacy, Path.Combine(root, "nope"));
            Assert.Equal("legacy", File.ReadAllText(Path.Combine(target2, AppConfig.FileName)));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
