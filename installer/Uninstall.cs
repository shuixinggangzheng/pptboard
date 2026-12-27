using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class UninstallProgram
{
    private const string WatcherExitEvent = @"Local\PPTBoardWatcherExitEvent";
    private const string OverlayExitEvent = @"Local\PPTBoardOverlayExitEvent";
    private const string AppRegKey = @"Software\PPTBoard";
    private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard";

    [STAThread]
    private static int Main(string[] args)
    {
        bool silent = false;
        foreach (string a in args)
        {
            if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, "-s", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, "/silent", StringComparison.OrdinalIgnoreCase))
            {
                silent = true;
            }
        }

        if (!silent)
        {
            var r = MessageBox.Show(
                "确定要卸载 PPTBoard 吗？",
                "PPTBoard 卸载",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (r != DialogResult.Yes)
                return 0;
        }

        string installDir = ResolveInstallDir();
        StopProcesses();
        CleanRegistry();
        ScheduleDirCleanup(installDir);

        if (!silent)
        {
            MessageBox.Show("PPTBoard 已卸载。", "PPTBoard 卸载", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return 0;
    }

    private static string ResolveInstallDir()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(AppRegKey))
            {
                if (key != null)
                {
                    string val = key.GetValue("InstallDir") as string;
                    if (!string.IsNullOrWhiteSpace(val))
                        return val;
                }
            }
        }
        catch { }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PPTBoard");
    }

    private static void SignalEvent(string name)
    {
        try
        {
            using (var ev = EventWaitHandle.OpenExisting(name))
            {
                ev.Set();
            }
        }
        catch { }
    }

    private static void StopProcesses()
    {
        SignalEvent(WatcherExitEvent);
        SignalEvent(OverlayExitEvent);
        Thread.Sleep(800);

        foreach (string name in new[] { "PPTBoardWatcher", "PPTBoard" })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    using (p)
                    {
                        try
                        {
                            if (!p.WaitForExit(1200))
                                p.Kill();
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }
    }

    private static void CleanRegistry()
    {
        try
        {
            using (var run = Registry.CurrentUser.OpenSubKey(RunRegKey, true))
            {
                if (run != null)
                    run.DeleteValue("PPTBoardWatcher", false);
            }
        }
        catch { }

        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(AppRegKey, false); } catch { }
    }

    private static void ScheduleDirCleanup(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return;

        string escaped = dir.Replace("\"", "");
        string cmd = string.Format(
            "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{0}\"",
            escaped);

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = cmd,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch { }
    }
}
