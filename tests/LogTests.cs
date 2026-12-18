using System;
using System.IO;
using Xunit;

namespace MaxDesktop.Tests;

[CollectionDefinition("Log", DisableParallelization = true)]
public class LogCollection { }

[Collection("Log")]
public class LogTests
{
    [Fact]
    public void DefaultOnlyWritesWarnAndError_VerboseWritesInfo()
    {
        var prevPath = Log.FilePath;
        var prevVerbose = Log.Verbose;
        var file = Path.Combine(Path.GetTempPath(), "MaxDesktop.Tests", Guid.NewGuid().ToString("N") + ".log");
        try
        {
            Log.FilePath = file;
            Log.Verbose = false;

            Log.Info("i1");
            Assert.False(File.Exists(file));

            Log.Warn("w1");
            Log.Error("e1");
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("i1", text);
            Assert.Contains("[WARN] w1", text);
            Assert.Contains("[ERROR] e1", text);

            Log.Verbose = true;
            Log.Info("i2");
            Assert.Contains("[INFO] i2", File.ReadAllText(file));
        }
        finally
        {
            Log.FilePath = prevPath;
            Log.Verbose = prevVerbose;
            try { if (File.Exists(file)) File.Delete(file); } catch { /* 忽略 */ }
        }
    }
}
