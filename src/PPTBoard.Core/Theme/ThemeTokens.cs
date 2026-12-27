using PPTBoard.Core.Models;

namespace PPTBoard.Core.Theme;

public static class ThemeTokens
{
    public static readonly InkColor DockBackground = new(0xCC, 0x1E, 0x20, 0x24);
    public static readonly InkColor DockBorder = new(0x40, 0xFF, 0xFF, 0xFF);
    public static readonly InkColor PanelBackground = new(0xF0, 0x24, 0x27, 0x2C);
    public static readonly InkColor PanelBorder = new(0x48, 0xFF, 0xFF, 0xFF);
    public static readonly InkColor BoardBackground = InkColor.White;
    public static readonly InkColor GrayBarBackground = new(0xFF, 0xF0, 0xF1, 0xF3);
    public static readonly InkColor GrayBarBorder = new(0xFF, 0xD6, 0xD8, 0xDC);
    public static readonly InkColor AccentRed = InkColor.Red;
    public static readonly InkColor AccentBlue = InkColor.Blue;
    public static readonly InkColor TextPrimary = new(0xFF, 0xF5, 0xF6, 0xF8);
    public static readonly InkColor TextDark = new(0xFF, 0x22, 0x24, 0x28);
    public static readonly InkColor TextMuted = new(0xFF, 0xA8, 0xAE, 0xB8);

    public const double DockCornerRadius = 12.0;
    public const double PanelCornerRadius = 14.0;
    public const double BoardCornerRadius = 0.0;

    public const int BoardSlideInMs = 260;
    public const int BoardSlideOutMs = 220;
    public const int DockFadeMs = 180;
    public const int LongPressMs = 500;
    public const int PollIntervalMs = 300;
    public const int ShowExitDebounceTicks = 3;
    public const int MaxUndoSteps = 100;
    public const int MaxWatcherRestarts = 3;
}
