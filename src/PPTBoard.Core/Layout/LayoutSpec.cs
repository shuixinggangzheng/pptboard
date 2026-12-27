using PPTBoard.Core.Models;

namespace PPTBoard.Core.Layout;

public sealed record LayoutMetrics(
    double ScreenWidth,
    double ScreenHeight,
    RectD DockRect,
    RectD BoardRect,
    RectD DrawingArea,
    RectD GrayBarRect,
    RectD PenDockRect,
    RectD ColorPanelRect,
    RectD PageMenuRect,
    RectD ClearSliderRect,
    RectD LoadingRect,
    RectD PenMenuRect,
    RectD ToolsMenuRect);

public static class LayoutSpec
{
    public const double BaselineWidth = 1920.0;
    public const double BaselineHeight = 1080.0;
    public const double BaselineBoardMarginX = 128.0;

    public const double DockWidth = 376.0;
    public const double DockHeight = 40.0;
    public const int DockButtonCount = 8;
    public const double DockButtonVisualSize = 40.0;
    public const double DockButtonGap = 4.0;
    public const double DockPaddingX = 14.0;

    public const double GrayBarHeight = 56.0;
    public const double PenDockWidth = 666.0;
    public const double PenDockHeight = 56.0;
    public const double BoardBottomMargin = PenDockHeight + DockHeight; // 96

    public const double ColorPanelWidth = 340.0;
    public const double ColorPanelHeight = 328.0;
    public const double ColorPanelExpandedHeight = 588.0;

    public const double ToolsMenuWidth = 296.0;
    public const double ToolsMenuHeight = 128.0;

    public const double PageMenuWidth = 320.0;
    public const double PageThumbnailWidth = 264.0;
    public const double PageThumbnailHeight = 148.0;

    public const double ClearSliderWidth = 300.0;
    public const double ClearSliderHeight = 56.0;

    public const double LoadingSize = 120.0;

    public const double PenMenuWidth = 148.0;
    public const double PenMenuHeight = 176.0;

    public static LayoutMetrics Compute(double screenW, double screenH)
    {
        if (screenW <= 0) screenW = BaselineWidth;
        if (screenH <= 0) screenH = BaselineHeight;

        var dockRect = new RectD(
            Math.Floor((screenW - DockWidth) / 2.0),
            screenH - DockHeight,
            DockWidth,
            DockHeight);

        double marginX = Math.Round(screenW * (BaselineBoardMarginX / BaselineWidth));
        double boardW = Math.Max(320.0, screenW - 2.0 * marginX);
        double boardH = Math.Max(240.0, screenH - BoardBottomMargin);
        var boardRect = new RectD(marginX, 0.0, boardW, boardH);

        double drawingH = Math.Max(100.0, boardH - GrayBarHeight);
        var drawingArea = new RectD(0.0, 0.0, boardW, drawingH);
        var grayBarRect = new RectD(0.0, drawingH, boardW, GrayBarHeight);

        double penDockW = Math.Min(PenDockWidth, Math.Max(320.0, screenW - 16.0));
        var penDockRect = new RectD(
            Math.Floor((screenW - penDockW) / 2.0),
            boardH,
            penDockW,
            PenDockHeight);

        double colorW = Math.Min(ColorPanelWidth, screenW - 16.0);
        double colorH = Math.Min(ColorPanelHeight, screenH - DockHeight - 16.0);
        double colorX = Math.Clamp(dockRect.X + DockButtonCenterX(3) - colorW * 0.5, 8.0, Math.Max(8.0, screenW - colorW - 8.0));
        double colorY = Math.Max(8.0, dockRect.Y - colorH - 8.0);
        var colorPanelRect = new RectD(colorX, colorY, colorW, colorH);

        double pageMenuW = Math.Min(PageMenuWidth, screenW);
        var pageMenuRect = new RectD(Math.Max(0.0, screenW - pageMenuW), 0.0, pageMenuW, boardH);

        double clearW = Math.Min(ClearSliderWidth, boardW - 32.0);
        var clearSliderRect = new RectD(
            boardRect.X + Math.Floor((boardW - clearW) / 2.0),
            Math.Max(8.0, boardH - GrayBarHeight - ClearSliderHeight - 12.0),
            clearW,
            ClearSliderHeight);

        var loadingRect = new RectD(
            Math.Floor((screenW - LoadingSize) / 2.0),
            Math.Floor((screenH - LoadingSize) / 2.0),
            LoadingSize,
            LoadingSize);

        // Pen button is index 3 (0=Pointer, 1=Prev, 2=Next, 3=Pen, 4=Eraser, 5=Board, 6=Tools, 7=EndShow)
        double penBtnCenterX = dockRect.X + DockButtonCenterX(3);
        double penMenuX = Math.Clamp(penBtnCenterX - PenMenuWidth / 2.0, 8.0, Math.Max(8.0, screenW - PenMenuWidth - 8.0));
        double penMenuY = Math.Max(8.0, dockRect.Y - PenMenuHeight - 8.0);
        var penMenuRect = new RectD(penMenuX, penMenuY, PenMenuWidth, PenMenuHeight);

        double toolsW = Math.Min(ToolsMenuWidth, screenW - 16.0);
        double toolsH = Math.Min(ToolsMenuHeight, screenH - DockHeight - 16.0);
        double toolsCenterX = dockRect.X + DockButtonCenterX(6);
        double toolsX = Math.Clamp(toolsCenterX - toolsW * 0.5, 8.0, Math.Max(8.0, screenW - toolsW - 8.0));
        double toolsY = Math.Max(8.0, dockRect.Y - toolsH - 8.0);
        var toolsMenuRect = new RectD(toolsX, toolsY, toolsW, toolsH);

        return new LayoutMetrics(
            screenW,
            screenH,
            dockRect,
            boardRect,
            drawingArea,
            grayBarRect,
            penDockRect,
            colorPanelRect,
            pageMenuRect,
            clearSliderRect,
            loadingRect,
            penMenuRect,
            toolsMenuRect);
    }

    public static double DockButtonCenterX(int index) =>
        DockPaddingX + index * (DockButtonVisualSize + DockButtonGap) + DockButtonVisualSize * 0.5;

    public static int NearestDockButtonIndex(double localX, int buttonCount = DockButtonCount)
    {
        if (buttonCount <= 1)
            return 0;

        int bestIdx = 0;
        double bestDist = double.MaxValue;
        for (int i = 0; i < buttonCount; i++)
        {
            double dist = Math.Abs(localX - DockButtonCenterX(i));
            if (dist < bestDist)
            {
                bestDist = dist;
                bestIdx = i;
            }
        }
        return bestIdx;
    }
}
