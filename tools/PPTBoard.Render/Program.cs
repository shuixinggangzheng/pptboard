using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PPTBoard.App.Board;
using PPTBoard.App.Boot;
using PPTBoard.App.Dock;
using PPTBoard.App.Host;
using PPTBoard.Core.Geometry;
using PPTBoard.Core.Models;
using PPTBoard.Ink;

namespace PPTBoard.Render;

internal static class Program
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--com")
        {
            var bridge = new PPTBoard.Wps.WpsBridge();
            bool attached = bridge.TryAttach();
            Console.WriteLine($"attached={attached} available={bridge.IsAvailable} slides={bridge.SlideCount} show={bridge.IsShowRunning} canNavigate={bridge.CanNavigate} pen={bridge.NativePenSupported} pos={bridge.CurrentPosition}");
            return;
        }

        string outDir = args.Length > 0 ? args[0] : "render";
        Directory.CreateDirectory(outDir);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PPTBoard;component/Theme/Styles.xaml")
        });

        var layout = LayoutSpec.Compute(1920, 1080);
        var engine = BuildInk();

        if (args.Length > 0 && args[0] == "--hostcheck")
        {
            int failures = RunHostCheck(layout);
            app.Shutdown();
            Environment.ExitCode = failures == 0 ? 0 : 1;
            return;
        }

        if (args.Length > 0 && args[0] == "--selftest")
        {
            int failures = RunSelfTest(layout);
            app.Shutdown();
            Environment.ExitCode = failures == 0 ? 0 : 1;
            return;
        }

        RenderContent(new MainDockWindow(layout), 332, 40, Path.Combine(outDir, "dock.png"));
        RenderContent(new PenDockWindow(layout, engine), 666, 56, Path.Combine(outDir, "pen-dock.png"));
        RenderContent(new BoardWindow(layout, engine), 1664, 984, Path.Combine(outDir, "board.png"));
        RenderElement(BuildWatercolorDemoHost(), 1200, 720, Path.Combine(outDir, "watercolor-demo.png"));
        RenderContent(new ColorPanelWindow(layout), 340, 500, Path.Combine(outDir, "color-panel.png"));
        RenderContent(new PenOptionsWindow(layout), 300, 48, Path.Combine(outDir, "pen-options.png"));
        RenderContent(new ClearSliderWindow(layout), 400, 44, Path.Combine(outDir, "clear-slider.png"));

        var menu = new PageMenuWindow(layout, engine);
        menu.Prepare();
        RenderContent(menu, 320, 1080, Path.Combine(outDir, "page-menu.png"));

        var loading = new LoadingDiscView
        {
            Width = 72,
            Height = 72,
            Progress = 0.95,
            CheckProgress = 1
        };
        RenderElement(loading, 72, 72, Path.Combine(outDir, "loading.png"));

        Console.WriteLine("rendered to " + Path.GetFullPath(outDir));
        app.Shutdown();
    }

    private static int RunSelfTest(LayoutSpec layout)
    {
        int failures = 0;
        void Check(string name, bool ok)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
            if (!ok) failures++;
        }

        void Click(Window window, string name)
        {
            if (window.FindName(name) is System.Windows.Controls.Button button)
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            else
                Check("find " + name, false);
        }

        var engine = new InkEngine();
        var dock = new MainDockWindow(layout);
        bool board = false, prev = false, next = false, pen = false, color = false, end = false, eraser = false;
        dock.BoardRequested += (_, _) => board = true;
        dock.PreviousRequested += (_, _) => prev = true;
        dock.NextRequested += (_, _) => next = true;
        dock.PenRequested += (_, _) => pen = true;
        dock.ColorRequested += (_, _) => color = true;
        dock.EndShowRequested += (_, _) => end = true;
        dock.EraserRequested += (_, _) => eraser = true;


        Click(dock, "BoardButton");
        Click(dock, "PrevButton");
        Click(dock, "NextButton");
        Click(dock, "PenButton");
        Click(dock, "ColorButton");
        Click(dock, "EndButton");
        Click(dock, "EraserButton");
        Check("dock board event", board);
        Check("dock prev event", prev);
        Check("dock next event", next);
        Check("dock pen event", pen);
        Check("dock color event", color);
        Check("dock end event", end);
        Check("dock eraser event", eraser);

        var penDock = new PenDockWindow(layout, engine);
        Click(penDock, "Preset0");
        Check("pen preset red", engine.Style.Color == InkColor.Red);
        Click(penDock, "Width3");
        Check("pen width 16", Math.Abs(engine.Style.Width - 16) < 0.01);

        var boardWindow = new BoardWindow(layout, engine);
        engine.PointerDown(1, 10, 10);
        engine.PointerMove(1, 120, 80);
        engine.PointerUp(1);
        int before = engine.Document.Current.Strokes.Count;
        Click(boardWindow, "UndoButton");
        Check("board undo removes stroke", engine.Document.Current.Strokes.Count == before - 1);

        Click(boardWindow, "EraserButton");
        Check("board eraser toggles tool", engine.Tool == InkTool.Eraser);

        engine.Document.AddPageAfterCurrent();
        var menu = new PageMenuWindow(layout, engine);
        menu.Prepare();
        var items = menu.FindName("ItemsPanel") as System.Windows.Controls.WrapPanel;
        Check("page menu item count", items is not null && items.Children.Count == engine.Document.PageCount);

        // 水彩笔渲染：中心半透明、湿边更淡、边界外纯白、两笔重叠加深。
        var wc = new InkEngine();
        wc.SetStyle(new PenStyle(InkColor.Red, 16));
        Stroke(wc, 1, new[] { (40, 80), (260, 80) });
        var one = RenderPagePixels(wc, 300, 160);
        byte Center(byte[] px, int x, int y) => px[(y * 300 + x) * 4 + 1];
        byte center = Center(one, 150, 80);
        byte edge = Center(one, 150, 90);
        byte outside = Center(one, 150, 105);
        Check("watercolor center translucent", center > 80 && center < 200);
        Check("watercolor wet edge lighter than center", edge > center + 15);
        Check("watercolor outside wash is white", outside > 248);

        Stroke(wc, 2, new[] { (150, 20), (150, 140) });
        var two = RenderPagePixels(wc, 300, 160);
        byte overlap = Center(two, 150, 80);
        byte single = Center(two, 60, 80);
        Check("watercolor overlap darkens", overlap + 20 < single);

        // 放映水彩覆盖层：放下笔点击穿透，拿起笔接收指针（只看扩展样式，窗口透明不干扰桌面）。
        var overlay = new SlideshowInkWindow(layout, new InkEngine()) { Opacity = 0 };
        overlay.Show();
        var overlayHwnd = new WindowInteropHelper(overlay).Handle;
        overlay.SetAnnotating(false);
        bool clickThrough = (GetWindowLong(overlayHwnd, GWL_EXSTYLE) & WS_EX_TRANSPARENT) != 0;
        overlay.SetAnnotating(true);
        bool captures = (GetWindowLong(overlayHwnd, GWL_EXSTYLE) & WS_EX_TRANSPARENT) == 0;
        overlay.SetAnnotating(false);
        overlay.Close();
        Check("slideshow overlay click-through when pen down", clickThrough);
        Check("slideshow overlay captures when pen up", captures);

        Console.WriteLine("SELFTEST " + (failures == 0 ? "PASS" : "FAIL") + " failures=" + failures);
        return failures;
    }

    private static InkEngine BuildInk()
    {
        var engine = new InkEngine();

        engine.SetStyle(new PenStyle(InkColor.Black, 6));
        Stroke(engine, 1, new[] { (300, 260), (520, 240), (760, 300), (980, 360) });

        engine.SetStyle(new PenStyle(InkColor.Red, 10));
        Stroke(engine, 2, new[] { (320, 460), (560, 520), (820, 470), (1050, 560) });

        engine.SetStyle(new PenStyle(InkColor.Blue, 16));
        Stroke(engine, 3, new[] { (340, 660), (620, 700), (900, 640), (1120, 720) });

        engine.Document.AddPageAfterCurrent();
        engine.SetStyle(new PenStyle(InkColor.Black, 6));
        Stroke(engine, 4, new[] { (300, 300), (800, 500), (1200, 380) });
        engine.Document.GoTo(0);

        return engine;
    }

    private static System.Windows.Controls.Border BuildWatercolorDemoHost()
    {
        var e = new InkEngine();
        e.SetStyle(new PenStyle(InkColor.Black, 6));
        Stroke(e, 1, new[] { (80, 120), (200, 78), (330, 120), (450, 78), (580, 110), (700, 150) });
        e.SetStyle(new PenStyle(InkColor.Red, 10));
        Stroke(e, 2, new[] { (96, 230), (220, 200), (350, 240), (480, 195), (610, 235), (740, 210) });
        e.SetStyle(new PenStyle(InkColor.Blue, 16));
        Stroke(e, 3, new[] { (100, 350), (260, 330), (430, 370), (600, 330), (760, 365) });
        e.SetStyle(new PenStyle(new InkColor(255, 0, 150, 136), 24));
        Stroke(e, 4, new[] { (120, 500), (280, 460), (430, 520), (600, 470), (780, 510) });
        e.SetStyle(new PenStyle(new InkColor(160, 142, 36, 170), 10));
        Stroke(e, 5, new[] { (160, 600), (300, 560), (450, 610), (620, 565), (800, 600) });
        e.SetStyle(new PenStyle(InkColor.Red, 24));
        Stroke(e, 6, new[] { (820, 110), (900, 180), (840, 270), (920, 330), (860, 430) });
        e.SetStyle(new PenStyle(InkColor.Blue, 10));
        Stroke(e, 7, new[] { (820, 280), (960, 250), (880, 380), (1000, 330) });
        e.SetStyle(new PenStyle(new InkColor(255, 253, 140, 20), 24));
        Stroke(e, 8, new[] { (850, 520), (880, 530) });
        e.SetStyle(new PenStyle(new InkColor(255, 0, 150, 136), 24));
        Stroke(e, 9, new[] { (980, 520), (1000, 520) });
        var layer = new InkLayer();
        layer.Attach(e);
        return new System.Windows.Controls.Border { Background = Brushes.White, Child = layer };
    }

    private static byte[] RenderPagePixels(InkEngine engine, int width, int height)
    {
        var layer = new InkLayer();
        layer.Attach(engine);
        var host = new System.Windows.Controls.Border { Background = Brushes.White, Child = layer };
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    /// <summary>放映水彩笔状态机离屏自检：不显示 dock，只把覆盖层透明度设为 0 后走拿起/放下/擦除/颜色同步。</summary>
    private static int RunHostCheck(LayoutSpec layout)
    {
        int failures = 0;
        void Check(string name, bool ok)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
            if (!ok) failures++;
        }

        var ink = new InkEngine();
        var bridge = new FakeSlideshowBridge();
        var host = new SlideshowHost(layout, ink, bridge);
        host.Start();
        var type = typeof(SlideshowHost);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(string name) => (T)type.GetField(name, flags)!.GetValue(host)!;
        void Call(string name) => type.GetMethod(name, flags)!.Invoke(host, null);

        var overlay = Field<SlideshowInkWindow>("_slideOverlay");
        var slideInk = Field<InkEngine>("_slideInk");
        var dock = Field<MainDockWindow>("_dock");
        overlay.Opacity = 0;

        Check("host overlay initially hidden", !overlay.IsVisible);
        Call("ToggleSlideshowPen");
        Check("host pen activates overlay", overlay.IsVisible && overlay.Annotating);
        slideInk.PointerDown(1, 10, 10);
        slideInk.PointerMove(1, 60, 10);
        slideInk.PointerUp(1);
        Check("host ink stroke recorded", slideInk.Document.Current.Strokes.Count == 1);

        Call("ToggleSlideshowPen");
        Check("host pen off keeps strokes and passes clicks", !overlay.Annotating && overlay.IsVisible && slideInk.Document.Current.Strokes.Count == 1);

        Call("ToggleEraser");
        Check("host eraser enters overlay eraser", overlay.Annotating && slideInk.Tool == InkTool.Eraser);
        slideInk.PointerDown(2, 30, 10);
        slideInk.PointerUp(2);
        Check("host overlay eraser removes stroke", slideInk.Document.Current.Strokes.Count == 0);

        Call("ToggleEraser");
        Check("host overlay eraser toggles back to pen", slideInk.Tool == InkTool.Pen && overlay.Annotating);
        Call("ToggleSlideshowPen");
        Check("host pen off hides empty overlay", !overlay.IsVisible);

        var color = new InkColor(255, 10, 20, 30);
        type.GetMethod("OnCustomColorChanged", flags)!.Invoke(host, new object[] { color });
        Check("host color sync to slideshow ink", slideInk.Style.Color == color);

        host.Dispose();
        Console.WriteLine("HOSTCHECK " + (failures == 0 ? "PASS" : "FAIL") + " failures=" + failures);
        return failures;
    }

    private static void Stroke(InkEngine engine, int pointerId, (int X, int Y)[] points)
    {
        engine.PointerDown(pointerId, points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++)
            engine.PointerMove(pointerId, points[i].X, points[i].Y);
        engine.PointerUp(pointerId);
    }

    private static void RenderContent(Window window, int width, int height, string path)
    {
        var content = (FrameworkElement)window.Content;
        RenderElement(content, width, height, path);
    }

    private static void RenderElement(FrameworkElement element, int width, int height, string path)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
