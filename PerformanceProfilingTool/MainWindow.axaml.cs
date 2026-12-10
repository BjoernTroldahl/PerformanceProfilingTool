using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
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

    private void ChannelCard_PointerEntered(object? sender, PointerEventArgs eventArgs)
    {
        if (sender is ToggleButton card)
        {
            SetHoveredChannelCard(card);
        }
    }

    private void Window_PointerMoved(object? sender, PointerEventArgs eventArgs)
    {
        var source = eventArgs.Source as Visual;
        while (source is not null && source is not ToggleButton)
        {
            source = source.GetVisualParent();
        }

        SetHoveredChannelCard(
            source is ToggleButton card && card.Classes.Contains("channel-card")
                ? card
                : null);
    }

    private void Window_PointerExited(object? sender, PointerEventArgs eventArgs) =>
        SetHoveredChannelCard(null);

    private void SetHoveredChannelCard(ToggleButton? card)
    {
        if (ReferenceEquals(hoveredChannelCard, card))
        {
            return;
        }

        hoveredChannelCard?.Classes.Remove("hovered");
        hoveredChannelCard = card;
        hoveredChannelCard?.Classes.Add("hovered");
    }
}