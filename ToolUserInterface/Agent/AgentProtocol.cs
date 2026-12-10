using System.Collections.Generic;

namespace PerformanceProfilingTool.Agent;

// Data contracts for the Unreal ProfilingAgent plugin's HTTP API (protocol version 1).
// Property names map to the agent's camelCase JSON through JsonSerializerDefaults.Web.

public sealed class AgentStatus
{
    public bool Ok { get; set; }

    public int ProtocolVersion { get; set; }

    public string AgentVersion { get; set; } = string.Empty;

    public string SessionId { get; set; } = string.Empty;

    public AgentProcessInfo Process { get; set; } = new();

    public AgentGameInfo Game { get; set; } = new();

    public AgentTraceInfo Trace { get; set; } = new();
}

public sealed class AgentProcessInfo
{
    public int Pid { get; set; }

    public string Machine { get; set; } = string.Empty;

    public string Project { get; set; } = string.Empty;

    public string EngineVersion { get; set; } = string.Empty;

    public string BuildConfiguration { get; set; } = string.Empty;

    public bool IsEditor { get; set; }

    public int Port { get; set; }
}

public sealed class AgentGameInfo
{
    /// <summary>server, listenServer, client, standalone or unknown.</summary>
    public string Role { get; set; } = "unknown";

    public string Map { get; set; } = string.Empty;

    /// <summary>PIE instance index, or -1 outside Play In Editor.</summary>
    public int PieInstance { get; set; } = -1;
}

public sealed class AgentTraceInfo
{
    public bool Active { get; set; }

    public string Destination { get; set; } = string.Empty;

    public List<AgentChannelState> Channels { get; set; } = new();

    /// <summary>
    /// NetTrace verbosity in the target (-NetTrace= or set at runtime by the agent).
    /// Null for agents that do not report it.
    /// </summary>
    public int? NetTraceVerbosity { get; set; }
}

public sealed class AgentChannelState
{
    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    /// <summary>Read-only channels cannot be toggled at runtime; they must be enabled with -trace= at launch.</summary>
    public bool ReadOnly { get; set; }
}

public sealed class AgentStartTraceResult
{
    public bool Ok { get; set; }

    public string Destination { get; set; } = string.Empty;

    /// <summary>Set for file traces: the full path of the .utrace file on the target machine.</summary>
    public string? FilePath { get; set; }
}

internal sealed class AgentResponse
{
    public bool Ok { get; set; }

    public string? Error { get; set; }
}

internal sealed class StartTraceRequest
{
    public string Destination { get; set; } = "host";

    public string? Host { get; set; }

    public string? FileName { get; set; }

    public string Channels { get; set; } = string.Empty;
}

internal sealed class SetChannelsRequest
{
    public List<string> Enable { get; set; } = new();

    public List<string> Disable { get; set; } = new();
}

internal sealed class BookmarkRequest
{
    public string Name { get; set; } = string.Empty;
}

internal sealed class NamedEventRequest
{
    public string Name { get; set; } = string.Empty;

    public string? Details { get; set; }
}

internal sealed class NetworkProfilerTraceRequest
{
    public string Destination { get; set; } = "host";

    public string? Host { get; set; }

    public string? FileName { get; set; }

    /// <summary>Comma-separated list of network profiling categories (e.g. "Replication,Networking,Packet").</summary>
    public string Categories { get; set; } = string.Empty;
}
