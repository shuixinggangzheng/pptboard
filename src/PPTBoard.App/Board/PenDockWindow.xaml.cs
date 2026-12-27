using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PPTBoard.App.Host;
using PPTBoard.Core.Models;

namespace PPTBoard.App.Board;

public partial class PenDockWindow : OverlayWindow
{
    private readonly Button[] _widthButtons;
    private bool _suppressSlider;

    public event Action<InkColor>? ColorSelected;
    public event Action<double>? WidthSelected;
    public event Action? CustomColorRequested;

    public PenDockWindow()
    {
        InitializeComponent();
        _widthButtons = [W3, W6, W10, W16, W24];
        SyncStyle(PenStyle.Default);
    }

    public UIElement VisualRoot => Root;

    public void SyncStyle(PenStyle style)
    {
        var white = Brushes.White;
        var transparent = Brushes.Transparent;

        SwatchRed.BorderBrush = style.Color == InkColor.Red ? white : transparent;
        SwatchBlue.BorderBrush = style.Color == InkColor.Blue ? white : transparent;
        SwatchBlack.BorderBrush = style.Color == InkColor.Black ? white : transparent;

        _suppressSlider = true;
        WidthSlider.Value = PenStyle.ClampWidth(style.Width);
        WidthLabel.Text = $"{Math.Round(style.Width):F0}";
        _suppressSlider = false;

        foreach (var btn in _widthButtons)
        {
            double w = Convert.ToDouble(btn.Tag);
            bool selected = Math.Abs(style.Width - w) < 0.5;
            btn.BorderBrush = selected ? white : transparent;
            btn.Background = selected ? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)) : transparent;
        }
    }

    private void OnRedClick(object sender, RoutedEventArgs e) => ColorSelected?.Invoke(InkColor.Red);
    private void OnBlueClick(object sender, RoutedEventArgs e) => ColorSelected?.Invoke(InkColor.Blue);
    private void OnBlackClick(object sender, RoutedEventArgs e) => ColorSelected?.Invoke(InkColor.Black);
    private void OnCustomColorClick(object sender, RoutedEventArgs e) => CustomColorRequested?.Invoke();

    private void OnWidthPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && double.TryParse(btn.Tag?.ToString(), out double w))
            WidthSelected?.Invoke(w);
    }

    private void OnWidthSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSlider || WidthLabel is null)
            return;

        double w = Math.Round(e.NewValue);
        WidthLabel.Text = $"{w:F0}";
        WidthSelected?.Invoke(w);
    }
}
