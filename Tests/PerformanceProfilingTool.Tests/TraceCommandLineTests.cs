using PerformanceProfilingTool.Models;

namespace PerformanceProfilingTool.Tests;

[TestClass]
public sealed class TraceCommandLineTests
{
    private static readonly ProfilingChannelDefinition Cpu = Channel("Cpu");
    private static readonly ProfilingChannelDefinition Frame = Channel("Frame");
    private static readonly ProfilingChannelDefinition MemAlloc = Channel("MemAlloc");
    private static readonly ProfilingChannelDefinition Net = Channel("Net", "-NetTrace=1");

    private static readonly ProfilingChannelDefinition[] Channels = [Cpu, Frame, MemAlloc, Net];

    private static readonly ProfilingChannelPreset[] Presets =
    [
        new() { Id = "default", Channels = ["Cpu", "Frame"] },
    ];

    [TestMethod]
    public void Build_WithNoChannels_ReturnsEmptySwitch() =>
        Assert.AreEqual("-trace=", TraceCommandLine.Build([]));

    [TestMethod]
    public void Build_AppendsLaunchArgumentsOnce()
    {
        var other = Channel("Other", "-NetTrace=1 -Extra");
        Assert.AreEqual("-trace=Cpu,Net,Other -NetTrace=1 -Extra", TraceCommandLine.Build([Cpu, Net, other]));
    }

    [TestMethod]
    public void Parse_IsCaseInsensitiveAndAcceptsChannelSuffix()
    {
        var result = Parse("-trace=cpu,FRAMEChannel");
        Assert.AreEqual(TraceChannelMention.InTraceList, result.GetMention("Cpu"));
        Assert.AreEqual(TraceChannelMention.InTraceList, result.GetMention("Frame"));
        Assert.AreEqual(0, result.UnknownTokens.Count);
    }

    [TestMethod]
    public void Parse_ReportsUnknownNamesAndSwitches()
    {
        var result = Parse("-trace=Cpu,Bogus -nope");
        CollectionAssert.AreEqual(new[] { "Bogus", "-nope" }, result.UnknownTokens.ToArray());
        Assert.AreEqual(TraceChannelMention.InTraceList, result.GetMention("Cpu"));
    }

    [TestMethod]
    public void Parse_ReportsDuplicates()
    {
        var result = Parse("-trace=Cpu,Frame,cpu");
        CollectionAssert.AreEqual(new[] { "cpu" }, result.DuplicateTokens.ToArray());
    }

    [TestMethod]
    public void Parse_AcceptsListWithoutSwitchAndMultipleLists()
    {
        var result = Parse("-trace=Cpu memalloc,  -trace=Frame");
        Assert.AreNotEqual(TraceChannelMention.None, result.GetMention("MemAlloc"));
        Assert.AreNotEqual(TraceChannelMention.None, result.GetMention("Frame"));
        Assert.AreNotEqual(TraceChannelMention.None, result.GetMention("Cpu"));
    }

    [TestMethod]
    public void Parse_ExpandsPresets()
    {
        var result = Parse("-trace=default");
        Assert.AreEqual(TraceChannelMention.InTraceList, result.GetMention("Cpu"));
        Assert.AreEqual(TraceChannelMention.InTraceList, result.GetMention("Frame"));
        Assert.AreEqual(0, result.UnknownTokens.Count);
        Assert.AreEqual(0, result.DuplicateTokens.Count);
    }

    [TestMethod]
    public void Parse_RecognisesLaunchArguments()
    {
        var result = Parse("-trace=Cpu -nettrace=1");
        Assert.IsTrue(result.GetMention("Net").HasFlag(TraceChannelMention.AllLaunchArgs));
        Assert.IsFalse(result.GetMention("Net").HasFlag(TraceChannelMention.InTraceList));
        Assert.AreEqual(0, result.UnknownTokens.Count);
    }

    [TestMethod]
    public void Parse_EmptyText_MentionsNothing()
    {
        var result = Parse("   ");
        Assert.AreEqual(0, result.Mentions.Count);
        Assert.AreEqual(0, result.UnknownTokens.Count);
    }

    [TestMethod]
    public void ShouldBeSelected_TypedChannelGetsSelected() =>
        Assert.IsTrue(TraceCommandLine.ShouldBeSelected(TraceChannelMention.InTraceList, hasLaunchArgs: false, isSelected: false));

    [TestMethod]
    public void ShouldBeSelected_TypedLaunchArgumentSelectsItsChannel() =>
        Assert.IsTrue(TraceCommandLine.ShouldBeSelected(
            TraceChannelMention.AllLaunchArgs | TraceChannelMention.SomeLaunchArgs, hasLaunchArgs: true, isSelected: false));

    [TestMethod]
    public void ShouldBeSelected_DeletedChannelGetsDeselected() =>
        Assert.IsFalse(TraceCommandLine.ShouldBeSelected(TraceChannelMention.None, hasLaunchArgs: false, isSelected: true));

    [TestMethod]
    public void ShouldBeSelected_DeletingLaunchArgumentDeselects() =>
        Assert.IsFalse(TraceCommandLine.ShouldBeSelected(TraceChannelMention.InTraceList, hasLaunchArgs: true, isSelected: true));

    [TestMethod]
    public void ShouldBeSelected_DeletingNameButKeepingLaunchArgumentDeselects() =>
        Assert.IsFalse(TraceCommandLine.ShouldBeSelected(
            TraceChannelMention.AllLaunchArgs | TraceChannelMention.SomeLaunchArgs, hasLaunchArgs: true, isSelected: true));

    [TestMethod]
    public void ShouldBeSelected_FullyPresentSelectedChannelStays() =>
        Assert.IsTrue(TraceCommandLine.ShouldBeSelected(
            TraceChannelMention.InTraceList | TraceChannelMention.AllLaunchArgs | TraceChannelMention.SomeLaunchArgs,
            hasLaunchArgs: true,
            isSelected: true));

    [TestMethod]
    public void RoundTrip_BuildThenParse_KeepsSelection()
    {
        var text = TraceCommandLine.Build([Cpu, Net]);
        var result = Parse(text);
        foreach (var channel in Channels)
        {
            var isSelected = channel == Cpu || channel == Net;
            Assert.AreEqual(
                isSelected,
                TraceCommandLine.ShouldBeSelected(result.GetMention(channel.Id), channel.AdditionalLaunchArgs is not null, isSelected),
                channel.Id);
        }
    }

    private static TraceCommandParseResult Parse(string text) => TraceCommandLine.Parse(text, Channels, Presets);

    private static ProfilingChannelDefinition Channel(string id, string? launchArgs = null) =>
        new() { Id = id, Name = id, AdditionalLaunchArgs = launchArgs };
}
