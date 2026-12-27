using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PPTBoard.Wps;

public sealed record ShowWindowMatch(nint Hwnd, uint Pid, string ProcessName, string ClassName, string Title, long Style, int Width, int Height);

public static class ShowWindowProbe
{
    private static readonly string[] OfficeProcessNames = ["wpp", "POWERPNT"];

    public static bool IsRunning() => FindSlideshowWindow() != 0;

    public static nint FindSlideshowWindow()
    {
        var match = FindMatches().FirstOrDefault();
        return match?.Hwnd ?? 0;
    }

    public static List<ShowWindowMatch> FindMatches()
    {
        var pidMap = CollectOfficePids();
        if (pidMap.Count == 0)
            return [];

        var matches = new List<ShowWindowMatch>();
        ComInterop.EnumWindows((hwnd, _) =>
        {
            if (!ComInterop.IsWindowVisible(hwnd) || ComInterop.IsIconic(hwnd))
                return true;

            ComInterop.GetWindowThreadProcessId(hwnd, out uint pid);
            if (!pidMap.TryGetValue(pid, out string? procName))
                return true;

            if (!ComInterop.GetWindowRect(hwnd, out var rect))
                return true;

            if (rect.Width < 320 || rect.Height < 200)
                return true;

            nint mon = ComInterop.MonitorFromWindow(hwnd, ComInterop.MONITOR_DEFAULTTONEAREST);
            var mi = new ComInterop.MONITORINFO { cbSize = Marshal.SizeOf<ComInterop.MONITORINFO>() };
            if (!ComInterop.GetMonitorInfo(mon, ref mi))
                return true;

            bool coversMonitor = rect.Width >= mi.rcMonitor.Width - 4 && rect.Height >= mi.rcMonitor.Height - 4;
            if (!coversMonitor)
                return true;

            long style = ComInterop.GetWindowStyle(hwnd);
            string cls = ComInterop.ReadClassName(hwnd);
            string title = ComInterop.ReadWindowText(hwnd);

            bool captionless = (style & ComInterop.WS_CAPTION) == 0;
            bool isPptShow = string.Equals(cls, "screenClass", StringComparison.OrdinalIgnoreCase);
            bool isWpsShow = string.Equals(cls, "Qt5QWindowIcon", StringComparison.OrdinalIgnoreCase) &&
                             (title.StartsWith("WPS Presentation Slide Show", StringComparison.OrdinalIgnoreCase) ||
                              title.Contains("幻灯片放映", StringComparison.Ordinal) ||
                              title.Contains("Slide Show", StringComparison.OrdinalIgnoreCase));

            // v0.1.1 tightened rule: maximized edit windows with WS_CAPTION do NOT count as slideshow.
            if (captionless || isPptShow || isWpsShow)
            {
                matches.Add(new ShowWindowMatch(hwnd, pid, procName, cls, title, style, rect.Width, rect.Height));
            }

            return true;
        }, 0);

        return matches;
    }

    public static string DescribeMatches()
    {
        var matches = FindMatches();
        if (matches.Count == 0)
            return "none";

        return string.Join("; ", matches.Select(m =>
            $"hwnd={m.Hwnd} proc={m.ProcessName}({m.Pid}) class={m.ClassName} title='{m.Title}' style=0x{m.Style:X} {m.Width}x{m.Height}"));
    }

    private static Dictionary<uint, string> CollectOfficePids()
    {
        var map = new Dictionary<uint, string>();
        foreach (string name in OfficeProcessNames)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    using (p)
                    {
                        map[(uint)p.Id] = name;
                    }
                }
            }
            catch
            {
                // Ignore transient process enumeration failures.
            }
        }
        return map;
    }
}
