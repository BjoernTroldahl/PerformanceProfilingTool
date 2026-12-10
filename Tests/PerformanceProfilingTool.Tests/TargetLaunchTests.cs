using PerformanceProfilingTool.Launch;
using PerformanceProfilingTool.Models;

namespace PerformanceProfilingTool.Tests;

[TestClass]
public sealed class TargetLaunchTests
{
    [TestMethod]
    public void Build_WithChannels_TracesToHostFromStartup() =>
        Assert.AreEqual(
            "-trace=Cpu,Net -NetTrace=1 -tracehost=127.0.0.1 -ProfilingAgentPort=9100 -windowed -log",
            TargetLaunchArguments.Build("-trace=Cpu,Net -NetTrace=1", hasChannels: true, " 127.0.0.1 ", 9100, " -windowed -log "));

    [TestMethod]
    public void Build_WithoutChannels_OmitsTraceArguments() =>
        Assert.AreEqual(
            "-ProfilingAgentPort=9200",
            TargetLaunchArguments.Build("-trace=", hasChannels: false, "127.0.0.1", 9200, null));

    [DataTestMethod]
    [DataRow("127.0.0.1", true)]
    [DataRow("build-pc.studio.local", true)]
    [DataRow("[::1]", true)]
    [DataRow("", false)]
    [DataRow("host name", false)]
    [DataRow("host\" -evil", false)]
    public void IsValidTraceHost(string host, bool expected) =>
        Assert.AreEqual(expected, TargetLaunchArguments.IsValidTraceHost(host));

    [TestMethod]
    public void Start_MissingExecutable_Throws() =>
        Assert.ThrowsException<TargetLaunchException>(() =>
            TargetProcess.Start(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe"), string.Empty));

    [TestMethod]
    public void Start_EmptyPath_Throws() =>
        Assert.ThrowsException<TargetLaunchException>(() => TargetProcess.Start("  ", string.Empty));

    [TestMethod]
    public void LaunchSettings_RoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "launch-settings.json");
        try
        {
            Assert.IsTrue(new LaunchSettings { ExecutablePath = @"C:\Game\Game.exe", ExtraArguments = "-log" }.TrySave(path));
            var loaded = LaunchSettings.Load(path);
            Assert.AreEqual(@"C:\Game\Game.exe", loaded.ExecutablePath);
            Assert.AreEqual("-log", loaded.ExtraArguments);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [TestMethod]
    public void LaunchSettings_MissingFile_ReturnsDefaults() =>
        Assert.AreEqual(string.Empty, LaunchSettings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")).ExecutablePath);

    [TestMethod]
    public void ShippedCatalog_LoadsAndNetCarriesNetTrace()
    {
        var catalog = ProfilingChannelCatalogLoader.Load(Path.Combine(AppContext.BaseDirectory, "insights-channels.json"));
        var net = catalog.Categories.SelectMany(category => category.Channels).Single(channel => channel.Id == "Net");
        StringAssert.Contains(net.AdditionalLaunchArgs, "-NetTrace=1");
        Assert.IsTrue(catalog.Presets.Any(preset => preset.Id == "default"));
    }
}
