using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PPTBoard.App.Host;
using PPTBoard.Ink;

namespace PPTBoard.App.Board;

public partial class PageMenuWindow : OverlayWindow
{
    private InkDocument? _doc;
    private double _boardW = 1664;
    private double _boardH = 928;
    private bool _confirmDelete;

    public event Action<int>? PageSelected;
    public event Action? AddPageRequested;
    public event Action<int>? DeletePageRequested;
    public event Action? CloseRequested;

    public PageMenuWindow()
    {
        InitializeComponent();
    }

    public UIElement VisualRoot => Root;

    public void Bind(InkDocument doc, double sourceDrawWidth, double sourceDrawHeight)
    {
        _doc = doc;
        _boardW = sourceDrawWidth;
        _boardH = sourceDrawHeight;
        _confirmDelete = false;
        BtnDeletePage.Content = "删除当前页";
        Refresh();
    }

    public void Refresh()
    {
        ThumbGrid.Children.Clear();
        if (_doc is null)
            return;

        for (int i = 0; i < _doc.Pages.Count; i++)
        {
            int idx = i;
            var page = _doc.Pages[i];
            bool isCurrent = i == _doc.CurrentIndex;

            var card = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(4),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(2),
                BorderBrush = isCurrent ? new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)) : Brushes.Transparent
            };

            var stack = new StackPanel();
            var thumb = new PageThumbnail
            {
                Width = 132,
                Height = 74,
                Page = page,
                SourceWidth = _boardW,
                SourceHeight = _boardH
            };
            stack.Children.Add(thumb);
            stack.Children.Add(new TextBlock
            {
                Text = $"第 {page.PageNumber} 页",
                Foreground = Brushes.White,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var btn = new Button
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Style = (Style)FindResource("CardButton"),
                Content = stack
            };
            btn.Click += (_, _) =>
            {
                _confirmDelete = false;
                BtnDeletePage.Content = "删除当前页";
                PageSelected?.Invoke(idx);
            };

            card.Child = btn;
            ThumbGrid.Children.Add(card);
        }

        BtnDeletePage.IsEnabled = _doc.PageCount > 0;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _confirmDelete = false;
        BtnDeletePage.Content = "删除当前页";
        CloseRequested?.Invoke();
    }

    private void OnAddPageClick(object sender, RoutedEventArgs e)
    {
        _confirmDelete = false;
        BtnDeletePage.Content = "删除当前页";
        AddPageRequested?.Invoke();
    }

    private void OnDeletePageClick(object sender, RoutedEventArgs e)
    {
        if (_doc is null)
            return;

        if (!_confirmDelete)
        {
            _confirmDelete = true;
            BtnDeletePage.Content = "确认删除？";
            return;
        }

        _confirmDelete = false;
        BtnDeletePage.Content = "删除当前页";
        DeletePageRequested?.Invoke(_doc.CurrentIndex);
    }
}
