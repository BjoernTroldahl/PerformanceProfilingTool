using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PerformanceProfilingTool.ViewModels;

namespace PerformanceProfilingTool;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel viewModel;
    private ToggleButton? hoveredChannelCard;

    public MainWindow()
    {
        InitializeComponent();
        viewModel = new MainWindowViewModel();
        DataContext = viewModel;

        // Tunnel so Enter/Escape reach us before the TextBox handles them.
        TraceCommandBox.AddHandler(KeyDownEvent, TraceCommandBox_KeyDown, RoutingStrategies.Tunnel);
    }

    private void TraceCommandBox_KeyDown(object? sender, KeyEventArgs eventArgs)
    {
        switch (eventArgs.Key)
        {
            case Key.Enter:
                viewModel.ApplyTraceCommandText();
                TraceCommandBox.CaretIndex = TraceCommandBox.Text?.Length ?? 0;
                eventArgs.Handled = true;
                break;
            case Key.Escape:
                viewModel.RevertTraceCommandText();
                eventArgs.Handled = true;
                break;
        }
    }

    private async void BrowseExecutable_Click(object? sender, RoutedEventArgs eventArgs)
    {
        var fileTypes = OperatingSystem.IsWindows()
            ? new[] { new FilePickerFileType("Executable") { Patterns = ["*.exe"] }, FilePickerFileTypes.All }
            : new[] { FilePickerFileTypes.All };

        IStorageFolder? startFolder = null;
        var currentDirectory = Path.GetDirectoryName(viewModel.TargetExecutablePath.Trim().Trim('"'));
        if (!string.IsNullOrEmpty(currentDirectory) && Directory.Exists(currentDirectory))
        {
            startFolder = await StorageProvider.TryGetFolderFromPathAsync(currentDirectory);
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the packaged game executable",
            AllowMultiple = false,
            FileTypeFilter = fileTypes,
            SuggestedStartLocation = startFolder,
        });

        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path is not null)
        {
            viewModel.TargetExecutablePath = path;
        }
    }

    private void Window_PointerMoved(object? sender, PointerEventArgs eventArgs)
    {
        if (hoveredChannelCard is not null && !hoveredChannelCard.IsPointerOver)
        {
            hoveredChannelCard.Classes.Remove("hovered");
            hoveredChannelCard = null;
        }
    }

    private void Window_PointerExited(object? sender, PointerEventArgs eventArgs)
    {
        hoveredChannelCard?.Classes.Remove("hovered");
        hoveredChannelCard = null;
    }

    private void ChannelCard_PointerEntered(object? sender, PointerEventArgs eventArgs)
    {
        if (sender is not ToggleButton card)
        {
            return;
        }

        hoveredChannelCard?.Classes.Remove("hovered");
        card.Classes.Add("hovered");
        hoveredChannelCard = card;
    }
}
