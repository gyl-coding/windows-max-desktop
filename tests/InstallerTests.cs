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

    [Fact]
    public void Decide_ChoosesExpectedAction()
    {
        Assert.Equal(InstallAction.Prompt, Installer.Decide(@"C:\DL", null));
        Assert.Equal(InstallAction.RunHere, Installer.Decide(@"D:\MaxDesktop", @"d:\maxdesktop\"));
        Assert.Equal(InstallAction.AutoInstall, Installer.Decide(@"C:\DL", @"D:\MaxDesktop"));
    }

    [Fact]
    public void ResolveInstallDir_PriorityAndGuards()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        string regDir = Path.Combine(root, "reg"), exeDir = Path.Combine(root, "exe"),
               autoDir = Path.Combine(root, "auto"), emptyAuto = Path.Combine(root, "emptyAuto"),
               missing = Path.Combine(root, "missing");
        try
        {
            foreach (var d in new[] { regDir, exeDir, autoDir, emptyAuto }) Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(autoDir, "MaxDesktop.exe"), "x");

            // 存在的注册表目录优先
            Assert.Equal(regDir, Installer.ResolveInstallDir(regDir, exeDir, exeDir, Path.Combine(autoDir, "MaxDesktop.exe")));
            // 注册表缺失，本地配置指的就是当前目录
            Assert.Equal(exeDir, Installer.ResolveInstallDir(missing, exeDir, exeDir, Path.Combine(autoDir, "MaxDesktop.exe")));
            // 本地配置指向其他目录时不采用，落回开机自启目录（需存在 exe）
            Assert.Equal(autoDir, Installer.ResolveInstallDir(missing, @"D:\Other", exeDir, Path.Combine(autoDir, "MaxDesktop.exe")));
            // 开机自启目录里没有 exe 返回 null
            Assert.Null(Installer.ResolveInstallDir(missing, null, exeDir, Path.Combine(emptyAuto, "MaxDesktop.exe")));
            // 全都没有返回 null
            Assert.Null(Installer.ResolveInstallDir(null, null, exeDir, null));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void CopyInto_EmptyAndOverwriteWithStaleOld()
    {
        var root = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N"));
        string src = Path.Combine(root, "src.exe"), dir1 = Path.Combine(root, "d1"), dir2 = Path.Combine(root, "d2");
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(src, "new");

            var dest1 = Installer.CopyInto(dir1, src);
            Assert.Equal("new", File.ReadAllText(dest1));

            Directory.CreateDirectory(dir2);
            File.WriteAllText(Path.Combine(dir2, "MaxDesktop.exe"), "old");
            File.WriteAllText(Path.Combine(dir2, UpdateApplier.OldFileName), "stale");

            var dest2 = Installer.CopyInto(dir2, src);
            Assert.Equal("new", File.ReadAllText(dest2));
            Assert.Equal("old", File.ReadAllText(Path.Combine(dir2, UpdateApplier.OldFileName)));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
