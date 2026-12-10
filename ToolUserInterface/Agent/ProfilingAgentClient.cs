using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PerformanceProfilingTool.Agent;

/// <summary>
/// Client for the Unreal ProfilingAgent plugin's HTTP API. One instance per connected game process.
/// All failures surface as <see cref="ProfilingAgentException"/>.
/// </summary>
public sealed class ProfilingAgentClient : IDisposable
{
    public const int SupportedProtocolVersion = 1;

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient http;

    public ProfilingAgentClient(Uri baseAddress, TimeSpan? timeout = null)
        : this(baseAddress, CreateDefaultHandler(), timeout)
    {
    }

    /// <summary>Allows tests to inject a fake handler.</summary>
    public ProfilingAgentClient(Uri baseAddress, HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(handler);

        BaseAddress = baseAddress;
        http = new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = baseAddress,
            Timeout = timeout ?? DefaultTimeout
        };
    }

    public Uri BaseAddress { get; }

    public static Uri CreateBaseAddress(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("Host must not be empty.", nameof(host));
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        return new UriBuilder(Uri.UriSchemeHttp, host.Trim(), port).Uri;
    }

    public async Task<AgentStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var status = await SendAsync<AgentStatus>(HttpMethod.Get, "api/v1/status", null, cancellationToken)
            .ConfigureAwait(false);

        if (status.ProtocolVersion != SupportedProtocolVersion)
        {
            throw new ProfilingAgentException(
                $"The agent uses protocol version {status.ProtocolVersion}, but this tool supports version "
                + $"{SupportedProtocolVersion}. Update the plugin or the tool so they match.");
        }

        return status;
    }

    public Task<AgentStartTraceResult> StartTraceToHostAsync(
        string traceHost,
        IEnumerable<string> channels,
        CancellationToken cancellationToken = default)
    {
        var request = new StartTraceRequest
        {
            Destination = "host",
            Host = traceHost,
            Channels = JoinChannels(channels)
        };
        return SendAsync<AgentStartTraceResult>(HttpMethod.Post, "api/v1/trace/start", request, cancellationToken);
    }

    public Task<AgentStartTraceResult> StartTraceToFileAsync(
        string fileName,
        IEnumerable<string> channels,
        CancellationToken cancellationToken = default)
    {
        var request = new StartTraceRequest
        {
            Destination = "file",
            FileName = fileName,
            Channels = JoinChannels(channels)
        };
        return SendAsync<AgentStartTraceResult>(HttpMethod.Post, "api/v1/trace/start", request, cancellationToken);
    }

    public Task StopTraceAsync(CancellationToken cancellationToken = default) =>
        SendAsync<AgentResponse>(HttpMethod.Post, "api/v1/trace/stop", new { }, cancellationToken);

    public Task SetChannelsAsync(
        IEnumerable<string> enable,
        IEnumerable<string> disable,
        CancellationToken cancellationToken = default)
    {
        var request = new SetChannelsRequest
        {
            Enable = enable.ToList(),
            Disable = disable.ToList()
        };
        return SendAsync<AgentResponse>(HttpMethod.Post, "api/v1/trace/channels", request, cancellationToken);
    }

    public Task AddBookmarkAsync(string name, CancellationToken cancellationToken = default) =>
        SendAsync<AgentResponse>(
            HttpMethod.Post,
            "api/v1/trace/bookmark",
            new BookmarkRequest { Name = name },
            cancellationToken);

    /// <summary>
    /// Adds a named event to the active trace with optional details.
    /// Named events are recorded in the trace and can be used as markers for analysis.
    /// </summary>
    public Task AddNamedEventAsync(string name, string? details = null, CancellationToken cancellationToken = default) =>
        SendAsync<AgentResponse>(
            HttpMethod.Post,
            "api/v1/trace/event",
            new NamedEventRequest { Name = name, Details = details },
            cancellationToken);

    /// <summary>
    /// Starts a NetworkProfiler trace to a remote host.
    /// NetworkProfiler captures network traffic and replication data.
    /// </summary>
    public Task<AgentStartTraceResult> StartNetworkProfilerToHostAsync(
        string traceHost,
        IEnumerable<string> categories,
        CancellationToken cancellationToken = default)
    {
        var request = new NetworkProfilerTraceRequest
        {
            Destination = "host",
            Host = traceHost,
            Categories = JoinCategories(categories)
        };
        return SendAsync<AgentStartTraceResult>(HttpMethod.Post, "api/v1/networkprofiler/start", request, cancellationToken);
    }

    /// <summary>
    /// Starts a NetworkProfiler trace to a file on the target machine.
    /// NetworkProfiler captures network traffic and replication data.
    /// </summary>
    public Task<AgentStartTraceResult> StartNetworkProfilerToFileAsync(
        string fileName,
        IEnumerable<string> categories,
        CancellationToken cancellationToken = default)
    {
        var request = new NetworkProfilerTraceRequest
        {
            Destination = "file",
            FileName = fileName,
            Categories = JoinCategories(categories)
        };
        return SendAsync<AgentStartTraceResult>(HttpMethod.Post, "api/v1/networkprofiler/start", request, cancellationToken);
    }

    /// <summary>
    /// Stops the active NetworkProfiler trace.
    /// </summary>
    public Task StopNetworkProfilerAsync(CancellationToken cancellationToken = default) =>
        SendAsync<AgentResponse>(HttpMethod.Post, "api/v1/networkprofiler/stop", new { }, cancellationToken);

    public void Dispose() => http.Dispose();

    private static string JoinChannels(IEnumerable<string> channels) =>
        string.Join(",", channels.Where(channel => !string.IsNullOrWhiteSpace(channel)).Select(channel => channel.Trim()));

    private static string JoinCategories(IEnumerable<string> categories) =>
        string.Join(",", categories.Where(category => !string.IsNullOrWhiteSpace(category)).Select(category => category.Trim()));

    private static HttpMessageHandler CreateDefaultHandler() =>
        new SocketsHttpHandler
        {
            // The agent is on the local network; never route it through a system proxy.
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(2),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken cancellationToken)
        where T : class
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: JsonOptions);
            // Ensure Content-Length header is set before sending the request.
            // This is required by some servers (including the Unreal HTTPServer).
            await request.Content.LoadIntoBufferAsync().ConfigureAwait(false);
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProfilingAgentException($"The agent at {BaseAddress} did not respond within {http.Timeout.TotalSeconds:0.#} s.");
        }
        catch (HttpRequestException exception)
        {
            throw new ProfilingAgentException(
                $"Could not reach the agent at {BaseAddress}. Is the game running with the ProfilingAgent plugin? ({exception.Message})",
                exception);
        }
        catch (ObjectDisposedException exception)
        {
            throw new ProfilingAgentException("The connection to the agent was closed.", exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var error = await TryReadErrorAsync(response, cancellationToken).ConfigureAwait(false);
                throw new ProfilingAgentException(
                    error ?? $"The agent returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).",
                    response.StatusCode);
            }

            try
            {
                return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken).ConfigureAwait(false)
                    ?? throw new ProfilingAgentException("The agent returned an empty response.");
            }
            catch (JsonException exception)
            {
                throw new ProfilingAgentException("The agent returned a response this tool could not read.", exception);
            }
        }
    }

    private static async Task<string?> TryReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var payload = await response.Content.ReadFromJsonAsync<AgentResponse>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(payload?.Error) ? null : payload.Error;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }
}

public sealed class ProfilingAgentException : Exception
{
    public ProfilingAgentException(string message)
        : base(message)
    {
    }

    public ProfilingAgentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ProfilingAgentException(string message, HttpStatusCode statusCode)
        : base(message)
    {
        StatusCode = statusCode;
    }

    /// <summary>HTTP status returned by the agent, when the agent answered.</summary>
    public HttpStatusCode? StatusCode { get; }
}