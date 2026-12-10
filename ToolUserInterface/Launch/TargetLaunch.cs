using System.Diagnostics;
using System.Text.Json;

namespace PerformanceProfilingTool.Launch;

/// <summary>Builds the command line for a packaged build launched by the tool. Pure logic.</summary>
public static class TargetLaunchArguments
{
    /// <summary>
    /// Combines the trace command (channels + their launch arguments), the trace destination,
    /// the agent port and the user's extra arguments. Tracing from the first frame is what
    /// makes startup-only channels (MemAlloc, Net with -NetTrace, ...) work.
    /// </summary>
    /// <param name="traceCommand">The canonical trace command, e.g. "-trace=Cpu,Net -NetTrace=1".</param>
    /// <param name="hasChannels">False when no channel is selected: the game starts without tracing.</param>
    public static string Build(
        string traceCommand,
        bool hasChannels,
        string traceHost,
        int agentPort,
        string? extraArguments)
    {
        var parts = new List<string>();
        if (hasChannels)
        {
            parts.Add(traceCommand.Trim());
            parts.Add($"-tracehost={traceHost.Trim()}");
        }

        parts.Add($"-ProfilingAgentPort={agentPort}");

        if (!string.IsNullOrWhiteSpace(extraArguments))
        {
            parts.Add(extraArguments.Trim());
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// A trace host goes on the game's command line unquoted, so only host-name and IP
    /// characters are accepted (same rule as the agent's trace/start endpoint).
    /// </summary>
    public static bool IsValidTraceHost(string host)
    {
        var trimmed = host.Trim();
        return trimmed.Length is > 0 and <= 253
            && trimmed.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_' or ':' or '[' or ']');
    }
}

/// <summary>Starts and stops one packaged game process.</summary>
public sealed class TargetProcess : IDisposable
{
    private readonly Process process;

    private TargetProcess(Process process)
    {
        this.process = process;
    }

    /// <summary>Raised on a thread-pool thread when the process exits.</summary>
    public event EventHandler? Exited;

    public int Id => process.Id;

    public bool HasExited
    {
        get
        {
            try
            {
                return process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    public int? ExitCode => HasExited ? process.ExitCode : null;

    /// <exception cref="TargetLaunchException">The file is missing or the process could not start.</exception>
    public static TargetProcess Start(string executablePath, string arguments)
    {
        var path = executablePath.Trim().Trim('"');
        if (path.Length == 0)
        {
            throw new TargetLaunchException("Choose the packaged game executable first.");
        }

        if (!File.Exists(path))
        {
            throw new TargetLaunchException($"The executable '{path}' does not exist.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = path,
            Arguments = arguments,
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? string.Empty,
            UseShellExecute = false,
        };

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
            {
                process.Dispose();
                throw new TargetLaunchException($"Could not start '{path}'.");
            }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            throw new TargetLaunchException($"Could not start '{path}': {exception.Message}", exception);
        }

        var target = new TargetProcess(process);
        process.Exited += (_, _) => target.Exited?.Invoke(target, EventArgs.Empty);
        return target;
    }

    /// <summary>
    /// Asks the game to close its window, then ends the process tree if it is still running
    /// after the grace period (packaged builds start through a bootstrap .exe that has a child).
    /// </summary>
    public async Task CloseAsync(TimeSpan gracePeriod)
    {
        if (HasExited)
        {
            return;
        }

        try
        {
            if (process.CloseMainWindow())
            {
                using var timeout = new CancellationTokenSource(gracePeriod);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                    return;
                }
                catch (OperationCanceledException)
                {
                    // Fall through to Kill.
                }
            }

            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Exited in the meantime.
        }
    }

    public void Dispose() => process.Dispose();
}

public sealed class TargetLaunchException : Exception
{
    public TargetLaunchException(string message)
        : base(message)
    {
    }

    public TargetLaunchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The last launch settings, kept in %LOCALAPPDATA%/PerformanceProfilingTool.</summary>
public sealed class LaunchSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string ExecutablePath { get; set; } = string.Empty;

    public string ExtraArguments { get; set; } = string.Empty;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PerformanceProfilingTool",
        "launch-settings.json");

    /// <summary>Returns defaults when the file is missing or unreadable; settings are a convenience.</summary>
    public static LaunchSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new LaunchSettings();
            }

            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<LaunchSettings>(stream, JsonOptions) ?? new LaunchSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new LaunchSettings();
        }
    }

    /// <summary>Best effort: a failure to save must not block a launch.</summary>
    public bool TrySave(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
