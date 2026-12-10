using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Input;
using PerformanceProfilingTool.Models;

namespace PerformanceProfilingTool.ViewModels;

public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private readonly string catalogPath = Path.Combine(
        AppContext.BaseDirectory,
        "Assets",
        "insights-channels.json");

    private string searchText = string.Empty;
    private bool isTargetRunning;
    private bool isProfiling;
    private bool isCatalogLoaded;
    private string catalogStatusMessage = "Loading channel catalog...";
    private string sessionStatusMessage =
        "Front-end preview only. No Unreal target is connected.";

    public MainWindowViewModel()
    {
        ReloadCatalogCommand = new RelayCommand(LoadCatalog);
        StartProfilingCommand = new RelayCommand(StartProfiling, () => IsCatalogLoaded && !IsProfiling);
        StopProfilingCommand = new RelayCommand(StopProfiling, () => IsProfiling);
        LoadCatalog();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ChannelGroupViewModel> Groups { get; } = new();

    public RelayCommand ReloadCatalogCommand { get; }

    public RelayCommand StartProfilingCommand { get; }

    public RelayCommand StopProfilingCommand { get; }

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
        IsTargetRunning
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
            SessionStatusMessage =
                "Front-end preview only. Start and stop update this UI; they do not control Unreal.";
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

    private void StartProfiling()
    {
        if (!GetChannels().Any(channel => channel.IsSelected == true))
        {
            SessionStatusMessage = "Select at least one channel before starting a trace.";
            return;
        }

        IsProfiling = true;
        SessionStatusMessage =
            $"Start request prepared with {TraceArgument}. Unreal integration is not connected.";
    }

    private void StopProfiling()
    {
        IsProfiling = false;
        SessionStatusMessage = "Preview stopped. No Unreal process was controlled.";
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

    public bool CanToggle => !(RequiresLaunch && IsTargetRunning);

    public string StatusLabel
    {
        get
        {
            if (RequiresLaunch && IsTargetRunning)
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
