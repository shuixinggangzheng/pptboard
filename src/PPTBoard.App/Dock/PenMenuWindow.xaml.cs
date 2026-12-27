using System.Windows;
using System.Windows.Media;
using PPTBoard.App.Host;
using PPTBoard.Core.Models;

namespace PPTBoard.App.Dock;

public partial class PenMenuWindow : OverlayWindow
{
    public event Action? PenSelected;
    public event Action? EraserSelected;
    public event Action? ArrowSelected;
    public event Action? ColorSelected;

    public PenMenuWindow()
    {
        InitializeComponent();
    }

    public UIElement VisualRoot => Root;

    public void SetColor(InkColor color)
    {
        MenuColorDot.Fill = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
    }

    private void OnPenClick(object sender, RoutedEventArgs e) => PenSelected?.Invoke();
    private void OnEraserClick(object sender, RoutedEventArgs e) => EraserSelected?.Invoke();
    private void OnArrowClick(object sender, RoutedEventArgs e) => ArrowSelected?.Invoke();
    private void OnColorClick(object sender, RoutedEventArgs e) => ColorSelected?.Invoke();
}
