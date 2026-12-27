using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PPTBoard.App.Host;
using PPTBoard.Core.Layout;
using PPTBoard.Core.Models;

namespace PPTBoard.App.Board;

public partial class ColorPanelWindow : OverlayWindow
{
    private readonly Button[] _widthButtons;
    private readonly (Button Button, InkColor Color)[] _colorButtons;
    private double _hue;
    private double _sat;
    private double _val;
    private double _alpha = 1.0;
    private double _width = PenStyle.Default.Width;
    private bool _suppress;
    private bool _isExpanded;

    public event Action<InkColor>? ColorChanged;
    public event Action<double>? WidthChanged;
    public event Action<bool>? ExpandedChanged;

    public ColorPanelWindow()
    {
        InitializeComponent();
        _widthButtons = [W3, W6, W10, W16, W24];
        _colorButtons =
        [
            (BtnRed, InkColor.Red),
            (BtnOrange, ParseHex("#FFFF7043")),
            (BtnYellow, ParseHex("#FFFBC02D")),
            (BtnGreen, ParseHex("#FF43A047")),
            (BtnBlue, InkColor.Blue),
            (BtnPurple, ParseHex("#FF8E24AA")),
            (BtnBlack, InkColor.Black),
            (BtnSlate, ParseHex("#FF5F6368")),
            (BtnPink, ParseHex("#FFE91E63")),
            (BtnCyan, ParseHex("#FF00ACC1")),
            (BtnBrown, ParseHex("#FF795548")),
            (BtnWhite, InkColor.White),
        ];

        Wheel.HueSaturationChanged += (h, s) =>
        {
            _hue = h;
            _sat = s;
            EmitCurrentColor();
        };

        SetColor(PenStyle.Default.Color, emit: false);
        SetWidth(PenStyle.Default.Width, emit: false);
    }

    public UIElement VisualRoot => Root;
    public bool IsExpanded => _isExpanded;
    public double CurrentBrightnessPercent => BrightnessSlider.Value;
    public double CurrentOpacityPercent => OpacitySlider.Value;

    public void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded)
            return;

        double oldHeight = Height > 0 ? Height : LayoutSpec.ColorPanelHeight;
        double bottom = Top + oldHeight;
        _isExpanded = expanded;

        CustomColorSection.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        BtnMoreColors.Content = expanded ? "收起调色盘 ▴" : "更多颜色 ▾";
        double targetH = expanded ? LayoutSpec.ColorPanelExpandedHeight : LayoutSpec.ColorPanelHeight;
        Height = targetH;
        Top = Math.Max(8.0, bottom - targetH);
        ExpandedChanged?.Invoke(expanded);
    }

    public void SetColor(InkColor color, bool emit = false)
    {
        var (h, s, v, a) = ColorMath.ToHsva(color);
        _hue = h;
        _sat = s;
        _val = v;
        _alpha = a;

        _suppress = true;
        BrightnessSlider.Value = Math.Round(v * 100.0);
        OpacitySlider.Value = Math.Round(a * 100.0);
        BrightnessValue.Text = $"{BrightnessSlider.Value:F0}%";
        OpacityValue.Text = $"{OpacitySlider.Value:F0}%";
        Wheel.SetHsv(_hue, _sat, _val);
        UpdatePreview(color);
        _suppress = false;

        if (emit)
            ColorChanged?.Invoke(color);
    }

    public void SetWidth(double width, bool emit = false)
    {
        _width = PenStyle.ClampWidth(width);

        _suppress = true;
        WidthSlider.Value = _width;
        PreviewWidthText.Text = $"{Math.Round(_width):F0}px";
        double dotSize = Math.Clamp(_width * 0.72, 4.0, 16.0);
        PreviewDot.Width = dotSize;
        PreviewDot.Height = dotSize;

        var activeRing = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5));
        var activeBg = new SolidColorBrush(Color.FromArgb(0x18, 0x1E, 0x88, 0xE5));
        foreach (var btn in _widthButtons)
        {
            double w = Convert.ToDouble(btn.Tag);
            bool selected = Math.Abs(_width - w) < 0.5;
            btn.BorderBrush = selected ? activeRing : Brushes.Transparent;
            btn.Background = selected ? activeBg : Brushes.Transparent;
        }
        _suppress = false;

        if (emit)
            WidthChanged?.Invoke(_width);
    }

    private void OnToggleMoreColors(object sender, RoutedEventArgs e) => SetExpanded(!_isExpanded);

    private void OnPresetColorClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
            SetColor(ParseHex(hex), emit: true);
    }

    private void OnWidthPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && double.TryParse(btn.Tag?.ToString(), out double w))
            SetWidth(w, emit: true);
    }

    private void OnWidthSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppress || _widthButtons is null || PreviewWidthText is null || PreviewDot is null || W3 is null)
            return;

        SetWidth(Math.Round(e.NewValue), emit: true);
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppress || _colorButtons is null || BrightnessSlider is null || OpacitySlider is null ||
            BrightnessValue is null || OpacityValue is null || Wheel is null)
            return;

        _val = BrightnessSlider.Value / 100.0;
        _alpha = OpacitySlider.Value / 100.0;
        BrightnessValue.Text = $"{BrightnessSlider.Value:F0}%";
        OpacityValue.Text = $"{OpacitySlider.Value:F0}%";
        Wheel.SetHsv(_hue, _sat, _val);
        EmitCurrentColor();
    }

    private void EmitCurrentColor()
    {
        var color = ColorMath.FromHsva(_hue, _sat, _val, _alpha);
        UpdatePreview(color);
        ColorChanged?.Invoke(color);
    }

    private void UpdatePreview(InkColor color)
    {
        var mediaColor = Color.FromArgb(color.A, color.R, color.G, color.B);
        PreviewDot.Fill = new SolidColorBrush(mediaColor);
        PreviewDot.Stroke = (color.R > 235 && color.G > 235 && color.B > 235)
            ? new SolidColorBrush(Color.FromRgb(0x98, 0xA2, 0xB3))
            : null;
        PreviewDot.StrokeThickness = PreviewDot.Stroke is null ? 0 : 1;

        var fallbackBlue = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5));
        foreach (var (btn, swatch) in _colorButtons)
        {
            bool match = color == swatch;
            if (!match)
            {
                btn.BorderBrush = Brushes.Transparent;
                continue;
            }

            bool isVeryLight = swatch.R > 235 && swatch.G > 235 && swatch.B > 235;
            btn.BorderBrush = isVeryLight
                ? fallbackBlue
                : new SolidColorBrush(Color.FromArgb(0xFF, swatch.R, swatch.G, swatch.B));
        }
    }

    private static InkColor ParseHex(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return new InkColor(c.A, c.R, c.G, c.B);
    }
}
