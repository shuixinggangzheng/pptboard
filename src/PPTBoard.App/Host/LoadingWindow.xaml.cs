using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PPTBoard.App.Host;

public partial class LoadingWindow : OverlayWindow
{
    public LoadingWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public UIElement VisualRoot => Root;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var anim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
    }
}
