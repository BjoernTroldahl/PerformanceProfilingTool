namespace PerformanceProfilingTool.Models;

/// <summary>How a channel is mentioned in a typed trace command.</summary>
[Flags]
public enum TraceChannelMention
{
    None = 0,

    /// <summary>Named in the -trace= list, directly or through a preset.</summary>
    InTraceList = 1,

    /// <summary>Every one of the channel's additional launch arguments is present.</summary>
    AllLaunchArgs = 2,

    /// <summary>At least one of the channel's additional launch arguments is present.</summary>
    SomeLaunchArgs = 4,
}

public sealed class TraceCommandParseResult
{
    public TraceCommandParseResult(
        IReadOnlyDictionary<string, TraceChannelMention> mentions,
        IReadOnlyList<string> unknownTokens,
        IReadOnlyList<string> duplicateTokens)
    {
        Mentions = mentions;
        UnknownTokens = unknownTokens;
        DuplicateTokens = duplicateTokens;
    }

    /// <summary>Mentioned channels by catalog ID (case-insensitive keys).</summary>
    public IReadOnlyDictionary<string, TraceChannelMention> Mentions { get; }

    /// <summary>Tokens that match no channel, preset or launch argument; dropped from the command.</summary>
    public IReadOnlyList<string> UnknownTokens { get; }

    /// <summary>Channels named more than once in the -trace= list; the repeats are dropped.</summary>
    public IReadOnlyList<string> DuplicateTokens { get; }

    public TraceChannelMention GetMention(string channelId) =>
        Mentions.TryGetValue(channelId, out var mention) ? mention : TraceChannelMention.None;
}

/// <summary>
/// Builds and parses the trace command shown in the preview box, e.g.
/// "-trace=Cpu,Frame,Net -NetTrace=1". Pure logic, no UI dependencies.
/// </summary>
public static class TraceCommandLine
{
    public const string TraceSwitch = "-trace=";

    private static readonly char[] Whitespace = [' ', '\t', '\r', '\n'];

    /// <summary>
    /// The canonical command for the given channels, in the order given: a -trace= list
    /// followed by each distinct additional launch argument.
    /// </summary>
    public static string Build(IEnumerable<ProfilingChannelDefinition> channels)
    {
        var ids = new List<string>();
        var launchArgs = new List<string>();
        var seenArgs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var channel in channels)
        {
            ids.Add(channel.Id);
            foreach (var argument in SplitArguments(channel.AdditionalLaunchArgs))
            {
                if (seenArgs.Add(argument))
                {
                    launchArgs.Add(argument);
                }
            }
        }

        var command = TraceSwitch + string.Join(",", ids);
        return launchArgs.Count == 0 ? command : command + " " + string.Join(" ", launchArgs);
    }

    /// <summary>
    /// Parses a typed command. Accepts "-trace=a,b" lists (any number of them), bare channel
    /// lists without the switch, preset names and channels' additional launch arguments.
    /// Channel names are case-insensitive and may carry Unreal's "Channel" suffix.
    /// </summary>
    public static TraceCommandParseResult Parse(
        string? text,
        IReadOnlyCollection<ProfilingChannelDefinition> channels,
        IReadOnlyCollection<ProfilingChannelPreset> presets)
    {
        var channelsByName = new Dictionary<string, ProfilingChannelDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var channel in channels)
        {
            channelsByName.TryAdd(NormalizeChannelName(channel.Id), channel);
        }

        var presetsByName = new Dictionary<string, ProfilingChannelPreset>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets)
        {
            presetsByName.TryAdd(preset.Id.Trim(), preset);
        }

        var mentions = new Dictionary<string, TraceChannelMention>(StringComparer.OrdinalIgnoreCase);
        var unknown = new List<string>();
        var duplicates = new List<string>();
        var presentArgs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Mark(string channelId, TraceChannelMention mention) =>
            mentions[channelId] = (mentions.TryGetValue(channelId, out var existing) ? existing : TraceChannelMention.None)
                | mention;

        var launchArgNames = new HashSet<string>(
            channels.SelectMany(channel => SplitArguments(channel.AdditionalLaunchArgs)),
            StringComparer.OrdinalIgnoreCase);

        foreach (var token in (text ?? string.Empty).Split(Whitespace, StringSplitOptions.RemoveEmptyEntries))
        {
            if (launchArgNames.Contains(token))
            {
                presentArgs.Add(token);
                continue;
            }

            string list;
            if (token.StartsWith(TraceSwitch, StringComparison.OrdinalIgnoreCase))
            {
                list = token[TraceSwitch.Length..];
            }
            else if (token.StartsWith('-'))
            {
                unknown.Add(token);
                continue;
            }
            else
            {
                list = token; // A channel list typed without the -trace= switch.
            }

            foreach (var rawName in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var name = NormalizeChannelName(rawName);
                if (channelsByName.TryGetValue(name, out var channel))
                {
                    if ((GetMention(mentions, channel.Id) & TraceChannelMention.InTraceList) != 0)
                    {
                        duplicates.Add(rawName);
                    }

                    Mark(channel.Id, TraceChannelMention.InTraceList);
                }
                else if (presetsByName.TryGetValue(rawName, out var preset))
                {
                    foreach (var presetChannel in preset.Channels)
                    {
                        if (channelsByName.TryGetValue(NormalizeChannelName(presetChannel), out var member))
                        {
                            Mark(member.Id, TraceChannelMention.InTraceList);
                        }
                    }
                }
                else
                {
                    unknown.Add(rawName);
                }
            }
        }

        foreach (var channel in channels)
        {
            var arguments = SplitArguments(channel.AdditionalLaunchArgs).ToList();
            if (arguments.Count == 0)
            {
                continue;
            }

            var present = arguments.Count(presentArgs.Contains);
            if (present == arguments.Count)
            {
                Mark(channel.Id, TraceChannelMention.AllLaunchArgs | TraceChannelMention.SomeLaunchArgs);
            }
            else if (present > 0)
            {
                Mark(channel.Id, TraceChannelMention.SomeLaunchArgs);
            }
        }

        return new TraceCommandParseResult(mentions, unknown, duplicates);
    }

    /// <summary>
    /// Whether a channel should be selected after the user edits the command.
    /// An unselected channel is selected when any of its text appears (its name or its
    /// launch argument). A selected channel stays selected only while all of its text is
    /// still there, so deleting either "net" or "-NetTrace=1" deselects Networking.
    /// </summary>
    public static bool ShouldBeSelected(TraceChannelMention mention, bool hasLaunchArgs, bool isSelected)
    {
        if (!isSelected)
        {
            return (mention & (TraceChannelMention.InTraceList | TraceChannelMention.SomeLaunchArgs)) != 0;
        }

        return (mention & TraceChannelMention.InTraceList) != 0
            && (!hasLaunchArgs || (mention & TraceChannelMention.AllLaunchArgs) != 0);
    }

    public static IEnumerable<string> SplitArguments(string? arguments) =>
        string.IsNullOrWhiteSpace(arguments)
            ? []
            : arguments.Split(Whitespace, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Trace channels are registered without the "Channel" suffix; accept both forms.</summary>
    public static string NormalizeChannelName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length > "Channel".Length
            && trimmed.EndsWith("Channel", StringComparison.OrdinalIgnoreCase)
                ? trimmed[..^"Channel".Length]
                : trimmed;
    }

    private static TraceChannelMention GetMention(Dictionary<string, TraceChannelMention> mentions, string id) =>
        mentions.TryGetValue(id, out var mention) ? mention : TraceChannelMention.None;
}
