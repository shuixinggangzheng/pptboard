using System.Windows;
using PPTBoard.App.Host;

namespace PPTBoard.App.Tools;

public partial class ToolsMenuWindow : OverlayWindow
{
    public event Action? ShapesRequested;
    public event Action? TimerRequested;
    public event Action? RandomPickerRequested;

    public ToolsMenuWindow()
    {
        InitializeComponent();
    }

    public UIElement VisualRoot => Root;

    private void OnShapesClick(object sender, RoutedEventArgs e) => ShapesRequested?.Invoke();
    private void OnTimerClick(object sender, RoutedEventArgs e) => TimerRequested?.Invoke();
    private void OnRandomPickerClick(object sender, RoutedEventArgs e) => RandomPickerRequested?.Invoke();
}