using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using PerformanceProfilingTool.Agent;
using PerformanceProfilingTool.Models;

namespace PerformanceProfilingTool.ViewModels;

public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private const int MaxConsecutivePollFailures = 3;

    private static readonly TimeSpan StatusPollInterval = TimeSpan.FromSeconds(1);

    private readonly string catalogPath = Path.Combine(
        AppContext.BaseDirectory,
        "Assets",
        "insights-channels.json");

    private readonly DispatcherTimer statusTimer;

    private string searchText = string.Empty;
    private bool isTargetRunning;
    private bool isProfiling;
    private bool isCatalogLoaded;
    private string catalogStatusMessage = "Loading channel catalog...";
    private string sessionStatusMessage = "Connect to a running Unreal target to start profiling.";

    private string agentHost = "127.0.0.1";
    private string agentPortText = "9100";
    private string traceHost = "127.0.0.1";
    private bool isAgentConnected;
    private string agentStatusMessage = "Not connected.";
    private ProfilingAgentClient? agentClient;
    private AgentStatus? lastAgentStatus;
    private bool isPollingStatus;
    private int consecutivePollFailures;

    // NamedEvents properties
    private string namedEventName = string.Empty;
    private string namedEventDetails = string.Empty;

    // NetworkProfiler properties
    private string networkProfilerHost = "127.0.0.1";
    private string networkProfilerFileName = "NetworkTrace";
    private bool isNetworkProfilerTracing;
    private bool networkProfilerReplication = true;
    private bool networkProfilerNetworking = true;
    private bool networkProfilerPacket;
    private string networkProfilerStatusMessage = "Not tracing.";

    public MainWindowViewModel()
    {
        ReloadCatalogCommand = new RelayCommand(LoadCatalog);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync, () => !IsAgentConnected);
        DisconnectCommand = new RelayCommand(
            () => Disconnect("Disconnected."),
            () => IsAgentConnected);
        StartProfilingCommand = new AsyncRelayCommand(
            StartProfilingAsync,
            () => IsCatalogLoaded && IsAgentConnected && !IsProfiling);
        StopProfilingCommand = new AsyncRelayCommand(
            StopProfilingAsync,
            () => IsAgentConnected && IsProfiling);

        // NamedEvents commands
        AddNamedEventCommand = new AsyncRelayCommand(
            AddNamedEventAsync,
            () => IsAgentConnected && IsProfiling && !string.IsNullOrWhiteSpace(NamedEventName));

        // NetworkProfiler commands
        StartNetworkProfilerHostCommand = new AsyncRelayCommand(
            StartNetworkProfilerHostAsync,
            () => IsAgentConnected && !IsNetworkProfilerTracing);
        StartNetworkProfilerFileCommand = new AsyncRelayCommand(
            StartNetworkProfilerFileAsync,
            () => IsAgentConnected && !IsNetworkProfilerTracing);
        StopNetworkProfilerCommand = new AsyncRelayCommand(
            StopNetworkProfilerAsync,
            () => IsAgentConnected && IsNetworkProfilerTracing);

        statusTimer = new DispatcherTimer { Interval = StatusPollInterval };
        statusTimer.Tick += OnStatusTimerTick;

        LoadCatalog();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ChannelGroupViewModel> Groups { get; } = new();

    public RelayCommand ReloadCatalogCommand { get; }

    public AsyncRelayCommand ConnectCommand { get; }

    public RelayCommand DisconnectCommand { get; }

    public AsyncRelayCommand StartProfilingCommand { get; }

    public AsyncRelayCommand StopProfilingCommand { get; }

    public AsyncRelayCommand AddNamedEventCommand { get; }

    public AsyncRelayCommand StartNetworkProfilerHostCommand { get; }

    public AsyncRelayCommand StartNetworkProfilerFileCommand { get; }

    public AsyncRelayCommand StopNetworkProfilerCommand { get; }

    /// <summary>Host name or IP of the machine running the game with the ProfilingAgent plugin.</summary>
    public string AgentHost
    {
        get => agentHost;
        set => SetProperty(ref agentHost, value);
    }

    /// <summary>Agent port (-ProfilingAgentPort=, default 9100; PIE instance N uses 9100 + N).</summary>
    public string AgentPortText
    {
        get => agentPortText;
        set => SetProperty(ref agentPortText, value);
    }

    /// <summary>
    /// Where the game should send the trace: this machine's address as seen from the game.
    /// 127.0.0.1 for a local game; this PC's LAN IP for a remote dedicated server.
    /// </summary>
    public string TraceHost
    {
        get => traceHost;
        set => SetProperty(ref traceHost, value);
    }

    public bool IsAgentConnected
    {
        get => isAgentConnected;
        private set
        {
            if (SetProperty(ref isAgentConnected, value))
            {
                OnPropertyChanged(nameof(TargetStateMessage));
                ConnectCommand.NotifyCanExecuteChanged();
                DisconnectCommand.NotifyCanExecuteChanged();
                StartProfilingCommand.NotifyCanExecuteChanged();
                StopProfilingCommand.NotifyCanExecuteChanged();
                AddNamedEventCommand.NotifyCanExecuteChanged();
                StartNetworkProfilerHostCommand.NotifyCanExecuteChanged();
                StartNetworkProfilerFileCommand.NotifyCanExecuteChanged();
                StopNetworkProfilerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string AgentStatusMessage
    {
        get => agentStatusMessage;
        private set => SetProperty(ref agentStatusMessage, value);
    }

    public string SearchText
    {
        get => searchText;
        set
        {
            if (SetProperty(ref searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public bool IsTargetRunning
    {
        get => isTargetRunning;
        set
        {
            if (SetProperty(ref isTargetRunning, value))
            {
                foreach (var channel in GetChannels())
                {
                    channel.IsTargetRunning = value;
                }

                OnPropertyChanged(nameof(TargetStateMessage));
            }
        }
    }

    public bool IsProfiling
    {
        get => isProfiling;
        private set
        {
            if (SetProperty(ref isProfiling, value))
            {
                StartProfilingCommand.NotifyCanExecuteChanged();
                StopProfilingCommand.NotifyCanExecuteChanged();
                AddNamedEventCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsCatalogLoaded
    {
        get => isCatalogLoaded;
        private set
        {
            if (SetProperty(ref isCatalogLoaded, value))
            {
                StartProfilingCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string CatalogStatusMessage
    {
        get => catalogStatusMessage;
        private set => SetProperty(ref catalogStatusMessage, value);
    }

    public string SessionStatusMessage
    {
        get => sessionStatusMessage;
        private set => SetProperty(ref sessionStatusMessage, value);
    }

    // NamedEvents properties
    public string NamedEventName
    {
        get => namedEventName;
        set
        {
            if (SetProperty(ref namedEventName, value))
            {
                AddNamedEventCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string NamedEventDetails
    {
        get => namedEventDetails;
        set => SetProperty(ref namedEventDetails, value);
    }

    // NetworkProfiler properties
    public string NetworkProfilerHost
    {
        get => networkProfilerHost;
        set => SetProperty(ref networkProfilerHost, value);
    }

    public string NetworkProfilerFileName
    {
        get => networkProfilerFileName;
        set => SetProperty(ref networkProfilerFileName, value);
    }

    public bool IsNetworkProfilerTracing
    {
        get => isNetworkProfilerTracing;
        private set
        {
            if (SetProperty(ref isNetworkProfilerTracing, value))
            {
                StartNetworkProfilerHostCommand.NotifyCanExecuteChanged();
                StartNetworkProfilerFileCommand.NotifyCanExecuteChanged();
                StopNetworkProfilerCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool NetworkProfilerReplication
    {
        get => networkProfilerReplication;
        set => SetProperty(ref networkProfilerReplication, value);
    }

    public bool NetworkProfilerNetworking
    {
        get => networkProfilerNetworking;
        set => SetProperty(ref networkProfilerNetworking, value);
    }

    public bool NetworkProfilerPacket
    {
        get => networkProfilerPacket;
        set => SetProperty(ref networkProfilerPacket, value);
    }

    public string NetworkProfilerStatusMessage
    {
        get => networkProfilerStatusMessage;
        private set => SetProperty(ref networkProfilerStatusMessage, value);
    }

    public string SelectedCountText
    {
        get
        {
            var count = GetChannels().Count(channel => channel.IsSelected == true);
            return $"{count} SELECTED";
        }
    }

    public string TraceArgument
    {
        get
        {
            var selected = GetChannels()
                .Where(channel => channel.IsSelected == true)
                .Select(channel => channel.Id);
            return $"-trace={string.Join(",", selected)}";
        }
    }

    public string TargetStateMessage =>
        IsAgentConnected
            ? "Connected to a running target. Channels already active are locked; startup-only channels need a relaunch."
            : IsTargetRunning
                ? "Target marked as running. Startup-only channels cannot be changed."
                : "Target is not running. Startup-only channels can be selected before launch.";

    private void LoadCatalog()
    {
        try
        {
            var catalog = ProfilingChannelCatalogLoader.Load(catalogPath);
            Groups.Clear();

            foreach (var category in catalog.Categories)
            {
                var group = new ChannelGroupViewModel(category.Name);
                foreach (var definition in category.Channels)
                {
                    var channel = new ProfilingChannelViewModel(definition, IsTargetRunning);
                    channel.PropertyChanged += OnChannelPropertyChanged;
                    group.Channels.Add(channel);
                }

                Groups.Add(group);
            }

            IsCatalogLoaded = true;
            CatalogStatusMessage =
                $"Loaded {GetChannels().Count()} channels from Assets/insights-channels.json.";
            ApplyFilter();
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(TraceArgument));

            if (lastAgentStatus is not null)
            {
                ApplyAgentStatus(lastAgentStatus);
            }
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or JsonException
                or InvalidDataException)
        {
            Groups.Clear();
            IsCatalogLoaded = false;
            CatalogStatusMessage = $"Could not load Assets/insights-channels.json: {exception.Message}";
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(TraceArgument));
        }
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        foreach (var group in Groups)
        {
            foreach (var channel in group.Channels)
            {
                channel.IsVisible =
                    query.Length == 0
                    || channel.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || channel.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || channel.Description.Contains(query, StringComparison.OrdinalIgnoreCase);
            }

            group.IsVisible = group.Channels.Any(channel => channel.IsVisible);
        }
    }

    private async Task ConnectAsync()
    {
        if (!int.TryParse(AgentPortText.Trim(), out var port) || port is < 1 or > 65535)
        {
            AgentStatusMessage = "Enter an agent port between 1 and 65535.";
            return;
        }

        Uri baseAddress;
        try
        {
            baseAddress = ProfilingAgentClient.CreateBaseAddress(AgentHost, port);
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException)
        {
            AgentStatusMessage = $"Invalid agent address: {exception.Message}";
            return;
        }

        AgentStatusMessage = $"Connecting to {baseAddress}...";
        var client = new ProfilingAgentClient(baseAddress);
        try
        {
            var status = await client.GetStatusAsync();

            agentClient = client;
            consecutivePollFailures = 0;
            IsAgentConnected = true;
            ApplyAgentStatus(status);
            statusTimer.Start();

            AgentStatusMessage =
                $"Connected: {status.Process.Project} {status.Game.Role} "
                + $"({status.Process.BuildConfiguration}{(status.Process.IsEditor ? ", PIE" : string.Empty)}, "
                + $"PID {status.Process.Pid}, {status.Process.Machine}).";
            SessionStatusMessage = status.Trace.Active
                ? $"Target is already tracing to {status.Trace.Destination}."
                : "Connected. Select runtime channels and press START PROFILING.";
        }
        catch (ProfilingAgentException exception)
        {
            client.Dispose();
            AgentStatusMessage = exception.Message;
        }
    }

    private void Disconnect(string message)
    {
        statusTimer.Stop();
        agentClient?.Dispose();
        agentClient = null;
        lastAgentStatus = null;
        consecutivePollFailures = 0;

        foreach (var channel in GetChannels())
        {
            channel.ClearTargetState();
        }

        IsAgentConnected = false;
        IsProfiling = false;
        IsNetworkProfilerTracing = false;
        IsTargetRunning = false;
        AgentStatusMessage = message;
    }

    private async void OnStatusTimerTick(object? sender, EventArgs eventArgs)
    {
        if (isPollingStatus || agentClient is null)
        {
            return;
        }

        isPollingStatus = true;
        try
        {
            await RefreshStatusAsync();
        }
        finally
        {
            isPollingStatus = false;
        }
    }

    /// <summary>Fetches the agent status and applies it. Disconnects after repeated failures.</summary>
    private async Task RefreshStatusAsync()
    {
        var client = agentClient;
        if (client is null)
        {
            return;
        }

        try
        {
            var status = await client.GetStatusAsync();
            if (!ReferenceEquals(client, agentClient))
            {
                return; // Disconnected or reconnected while the request was in flight.
            }

            consecutivePollFailures = 0;
            ApplyAgentStatus(status);
        }
        catch (ProfilingAgentException exception)
        {
            if (!ReferenceEquals(client, agentClient))
            {
                return;
            }

            consecutivePollFailures++;
            if (consecutivePollFailures >= MaxConsecutivePollFailures)
            {
                Disconnect($"Lost connection to the agent: {exception.Message}");
                SessionStatusMessage = "The target closed or stopped responding.";
            }
        }
    }

    private void ApplyAgentStatus(AgentStatus status)
    {
        lastAgentStatus = status;
        IsTargetRunning = true;
        IsProfiling = status.Trace.Active;

        var targetChannels = new Dictionary<string, AgentChannelState>(StringComparer.OrdinalIgnoreCase);
        foreach (var channel in status.Trace.Channels)
        {
            targetChannels.TryAdd(NormalizeChannelName(channel.Name), channel);
        }

        foreach (var channel in GetChannels())
        {
            if (targetChannels.TryGetValue(NormalizeChannelName(channel.Id), out var state))
            {
                channel.ApplyTargetState(state.Enabled, state.ReadOnly);
            }
            else
            {
                // The channel is not registered in this process (e.g. its plugin is not loaded).
                channel.ApplyTargetState(null, readOnlyOnTarget: false);
            }
        }
    }

    private async Task StartProfilingAsync()
    {
        var client = agentClient;
        if (client is null)
        {
            return;
        }

        var host = TraceHost.Trim();
        if (host.Length == 0)
        {
            SessionStatusMessage = "Enter the trace server host (this machine's address as seen by the game).";
            return;
        }

        // Channels the user picked that the target can still switch on at runtime.
        var channels = GetChannels()
            .Where(channel => channel.IsSelected == true && channel.CanToggle)
            .Select(channel => channel.Id)
            .ToList();

        var alreadyActive = GetChannels().Count(channel => channel.EnabledOnTarget == true);
        if (channels.Count == 0 && alreadyActive == 0)
        {
            SessionStatusMessage = "Select at least one channel before starting a trace.";
            return;
        }

        SessionStatusMessage = $"Starting trace to {host}...";
        try
        {
            await client.StartTraceToHostAsync(host, channels);
            SessionStatusMessage = channels.Count > 0
                ? $"Tracing to {host} with {string.Join(", ", channels)} (plus channels already active)."
                : $"Tracing to {host} with the channels already active on the target.";
        }
        catch (ProfilingAgentException exception)
        {
            SessionStatusMessage = $"Could not start the trace: {exception.Message}";
        }

        await RefreshStatusAsync();
    }

    private async Task StopProfilingAsync()
    {
        var client = agentClient;
        if (client is null)
        {
            return;
        }

        SessionStatusMessage = "Stopping trace...";
        try
        {
            await client.StopTraceAsync();
            SessionStatusMessage = "Trace stopped. Open it in Unreal Insights.";
        }
        catch (ProfilingAgentException exception)
        {
            SessionStatusMessage = $"Could not stop the trace: {exception.Message}";
        }

        await RefreshStatusAsync();
    }

    private async Task AddNamedEventAsync()
    {
        var client = agentClient;
        if (client is null || string.IsNullOrWhiteSpace(NamedEventName))
        {
            return;
        }

        try
        {
            await client.AddNamedEventAsync(NamedEventName.Trim(), NamedEventDetails.Trim());
            SessionStatusMessage = $"Added named event: {NamedEventName}";
            NamedEventName = string.Empty;
            NamedEventDetails = string.Empty;
        }
        catch (ProfilingAgentException exception)
        {
            SessionStatusMessage = $"Could not add named event: {exception.Message}";
        }
    }

    private async Task StartNetworkProfilerHostAsync()
    {
        var client = agentClient;
        if (client is null)
        {
            return;
        }

        var host = NetworkProfilerHost.Trim();
        if (host.Length == 0)
        {
            NetworkProfilerStatusMessage = "Enter the trace server host.";
            return;
        }

        var categories = new List<string>();
        if (NetworkProfilerReplication) categories.Add("Replication");
        if (NetworkProfilerNetworking) categories.Add("Networking");
        if (NetworkProfilerPacket) categories.Add("Packet");

        if (categories.Count == 0)
        {
            NetworkProfilerStatusMessage = "Select at least one category to trace.";
            return;
        }

        NetworkProfilerStatusMessage = $"Starting NetworkProfiler to {host}...";
        try
        {
            await client.StartNetworkProfilerToHostAsync(host, categories);
            IsNetworkProfilerTracing = true;
            NetworkProfilerStatusMessage = $"NetworkProfiler tracing to {host}: {string.Join(", ", categories)}";
        }
        catch (ProfilingAgentException exception)
        {
            NetworkProfilerStatusMessage = $"Could not start NetworkProfiler: {exception.Message}";
        }
    }

    private async Task StartNetworkProfilerFileAsync()
    {
        var client = agentClient;
        if (client is null)
        {
            return;
        }

        var fileName = NetworkProfilerFileName.Trim();
        if (fileName.Length == 0)
        {
            NetworkProfilerStatusMessage = "Enter a file name for the trace.";
            return;
        }

        var categories = new List<string>();
        if (NetworkProfilerReplication) categories.Add("Replication");
        if (NetworkProfilerNetworking) categories.Add("Networking");
        if (NetworkProfilerPacket) categories.Add("Packet");

        if (categories.Count == 0)
        {
            NetworkProfilerStatusMessage = "Select at least one category to trace.";
            return;
        }

        NetworkProfilerStatusMessage = $"Starting NetworkProfiler to file: {fileName}...";
        try
        {
            await client.StartNetworkProfilerToFileAsync(fileName, categories);
            IsNetworkProfilerTracing = true;
            NetworkProfilerStatusMessage = $"NetworkProfiler writing to {fileName}: {string.Join(", ", categories)}";
        }
        catch (ProfilingAgentException exception)
        {
            NetworkProfilerStatusMessage = $"Could not start NetworkProfiler: {exception.Message}";
        }
    }

    private async Task StopNetworkProfilerAsync()
    {
        var client = agentClient;
        if (client is null)
        {
            return;
        }

        NetworkProfilerStatusMessage = "Stopping NetworkProfiler...";
        try
        {
            await client.StopNetworkProfilerAsync();
            IsNetworkProfilerTracing = false;
            NetworkProfilerStatusMessage = "NetworkProfiler stopped.";
        }
        catch (ProfilingAgentException exception)
        {
            NetworkProfilerStatusMessage = $"Could not stop NetworkProfiler: {exception.Message}";
        }
    }

    /// <summary>Trace channels are registered without the "Channel" suffix; accept both forms.</summary>
    internal static string NormalizeChannelName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length > "Channel".Length
            && trimmed.EndsWith("Channel", StringComparison.OrdinalIgnoreCase)
                ? trimmed[..^"Channel".Length]
                : trimmed;
    }

    private IEnumerable<ProfilingChannelViewModel> GetChannels() =>
        Groups.SelectMany(group => group.Channels);

    private void OnChannelPropertyChanged(object? sender, PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(ProfilingChannelViewModel.IsSelected))
        {
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(TraceArgument));
            StartProfilingCommand.NotifyCanExecuteChanged();
        }
    }

    private bool SetProperty<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class ChannelGroupViewModel : INotifyPropertyChanged
{
    private bool isVisible = true;

    public ChannelGroupViewModel(string name)
    {
        Name = name;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }

    public ObservableCollection<ProfilingChannelViewModel> Channels { get; } = new();

    public bool IsVisible
    {
        get => isVisible;
        set
        {
            if (isVisible == value)
            {
                return;
            }

            isVisible = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsVisible)));
        }
    }

    public string ChannelCountText => $"{Channels.Count} CHANNELS";
}

public sealed class ProfilingChannelViewModel : INotifyPropertyChanged
{
    private bool? isSelected;
    private bool isVisible = true;
    private bool isTargetRunning;
    private bool? enabledOnTarget;
    private bool readOnlyOnTarget;

    public ProfilingChannelViewModel(
        ProfilingChannelDefinition definition,
        bool targetIsRunning)
    {
        Id = definition.Id;
        Name = definition.Name;
        Description = definition.Description ?? string.Empty;
        RequiresLaunch = definition.RequiresLaunch;
        AlreadyEnabled = definition.AlreadyEnabled;
        isTargetRunning = targetIsRunning;
        isSelected = definition.AlreadyEnabled;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; }

    public string Name { get; }

    public string Description { get; }

    public bool RequiresLaunch { get; }

    public bool AlreadyEnabled { get; }

    public bool? IsSelected
    {
        get => isSelected;
        set
        {
            var selected = value == true;
            if (isSelected == selected)
            {
                return;
            }

            isSelected = selected;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusLabel));
        }
    }

    public bool IsVisible
    {
        get => isVisible;
        set
        {
            if (isVisible == value)
            {
                return;
            }

            isVisible = value;
            OnPropertyChanged();
        }
    }

    public bool IsTargetRunning
    {
        get => isTargetRunning;
        set
        {
            if (isTargetRunning == value)
            {
                return;
            }

            isTargetRunning = value;
            OnPropertyChanged(nameof(CanToggle));
            OnPropertyChanged(nameof(StatusLabel));
        }
    }

    /// <summary>
    /// Whether the connected target reports this channel as enabled; null when not connected
    /// or when the target does not have the channel.
    /// </summary>
    public bool? EnabledOnTarget => enabledOnTarget;

    public bool CanToggle =>
        enabledOnTarget != true
        && !(IsTargetRunning && (RequiresLaunch || readOnlyOnTarget));

    public string StatusLabel
    {
        get
        {
            if (enabledOnTarget == true)
            {
                return "ACTIVE ON TARGET";
            }

            if (IsTargetRunning && (RequiresLaunch || readOnlyOnTarget))
            {
                return "REQUIRES RESTART";
            }

            if (IsSelected == true)
            {
                return AlreadyEnabled ? "ALREADY ACTIVE" : "ENABLED";
            }

            return RequiresLaunch ? "STARTUP ONLY" : "RUNTIME";
        }
    }

    /// <summary>Applies the channel state reported by the connected agent.</summary>
    public void ApplyTargetState(bool? enabled, bool readOnlyOnTarget)
    {
        if (enabledOnTarget == enabled && this.readOnlyOnTarget == readOnlyOnTarget)
        {
            return;
        }

        enabledOnTarget = enabled;
        this.readOnlyOnTarget = readOnlyOnTarget;

        if (enabled == true)
        {
            IsSelected = true;
        }

        OnPropertyChanged(nameof(EnabledOnTarget));
        OnPropertyChanged(nameof(CanToggle));
        OnPropertyChanged(nameof(StatusLabel));
    }

    public void ClearTargetState() => ApplyTargetState(null, readOnlyOnTarget: false);

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class RelayCommand : ICommand
{
    private readonly Action execute;
    private readonly Func<bool>? canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        this.execute = execute;
        this.canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => execute();

    public void NotifyCanExecuteChanged() =>
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Command for async work. Disables itself while running so a request cannot be sent twice.
/// The delegate is expected to handle its own expected errors.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> execute;
    private readonly Func<bool>? canExecute;
    private bool isRunning;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        this.execute = execute;
        this.canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsRunning => isRunning;

    public bool CanExecute(object? parameter) => !isRunning && (canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        isRunning = true;
        NotifyCanExecuteChanged();
        try
        {
            await execute();
        }
        finally
        {
            isRunning = false;
            NotifyCanExecuteChanged();
        }
    }

    public void NotifyCanExecuteChanged() =>
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
