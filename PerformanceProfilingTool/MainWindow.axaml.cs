using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using PerformanceProfilingTool.ViewModels;

namespace PerformanceProfilingTool;

public partial class MainWindow : Window
{
    private ToggleButton? hoveredChannelCard;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainWindowViewModel();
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
