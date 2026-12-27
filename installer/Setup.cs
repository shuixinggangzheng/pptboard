using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class SetupProgram
{
    private const string ProductName = "PPTBoard";
    private const string Version = "1.0.0";
    private const string Publisher = "PPTBoard Contributors";
    private const string AppRegKey = @"Software\PPTBoard";
    private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PPTBoard";
    private const string WatcherExitEvent = @"Local\PPTBoardWatcherExitEvent";
    private const string OverlayExitEvent = @"Local\PPTBoardOverlayExitEvent";

    private static string LogPath
    {
        get { return Path.Combine(Path.GetTempPath(), "PPTBoardSetup.log"); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        bool silent = false;
        string customDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, "-s", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, "/silent", StringComparison.OrdinalIgnoreCase))
            {
                silent = true;
            }
            else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
            {
                customDir = a.Substring(3).Trim('"');
            }
        }

        string installDir = string.IsNullOrWhiteSpace(customDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PPTBoard")
            : customDir;

        if (silent)
        {
            try
            {
                Install(installDir, null);
                return 0;
            }
            catch (Exception ex)
            {
                Log("FATAL: " + ex);
                return 1;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupForm(installDir));
        return 0;
    }

    internal static void Log(string message)
    {
        try
        {
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss.fff} {1}{2}", DateTime.Now, message, Environment.NewLine);
            File.AppendAllText(LogPath, line);
        }
        catch { }
    }

    internal static void Install(string installDir, Action<string> progress)
    {
        Action<string> report = msg =>
        {
            Log(msg);
            if (progress != null) progress(msg);
        };

        report("Starting PPTBoard " + Version + " setup -> " + installDir);

        report("Stopping existing PPTBoard processes (if any)...");
        StopExistingProcesses();

        Directory.CreateDirectory(installDir);

        string tempZip = Path.Combine(Path.GetTempPath(), "pptboard_payload_" + Guid.NewGuid().ToString("N") + ".zip");
        string tempExtract = Path.Combine(Path.GetTempPath(), "pptboard_extract_" + Guid.NewGuid().ToString("N"));
        try
        {
            report("Extracting embedded payload...");
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (stream == null)
                    throw new InvalidOperationException("Embedded resource 'payload.zip' not found.");
                using (var fs = File.Create(tempZip))
                {
                    stream.CopyTo(fs);
                }
            }

            ZipFile.ExtractToDirectory(tempZip, tempExtract);

            string appSrc = Path.Combine(tempExtract, "app");
            if (!Directory.Exists(appSrc))
                throw new InvalidOperationException("Payload missing 'app' directory.");

            report("Copying files to " + installDir + "...");
            CopyDirectoryOverwrite(appSrc, installDir);

            string uninstallSrc = Path.Combine(tempExtract, "uninstall.exe");
            if (File.Exists(uninstallSrc))
                File.Copy(uninstallSrc, Path.Combine(installDir, "uninstall.exe"), true);

            string installPs1Src = Path.Combine(tempExtract, "install.ps1");
            if (File.Exists(installPs1Src))
                File.Copy(installPs1Src, Path.Combine(installDir, "install.ps1"), true);
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true); } catch { }
        }

        // Remove stale satellite language directories left over by older versions.
        string[] allowedDirs = { "zh-Hans", "en", "Assets", "runtimes" };
        foreach (string dir in Directory.GetDirectories(installDir))
        {
            string name = Path.GetFileName(dir);
            if (string.Equals(name, "logs", StringComparison.OrdinalIgnoreCase))
                continue;

            bool keep = false;
            foreach (string ok in allowedDirs)
            {
                if (string.Equals(name, ok, StringComparison.OrdinalIgnoreCase))
                {
                    keep = true;
                    break;
                }
            }
            if (!keep)
            {
                try { Directory.Delete(dir, true); Log("Removed stale folder: " + name); } catch { }
            }
        }

        string watcherExe = Path.Combine(installDir, "PPTBoardWatcher.exe");
        string uninstallExe = Path.Combine(installDir, "uninstall.exe");

        report("Writing HKCU registry entries...");
        using (var appKey = Registry.CurrentUser.CreateSubKey(AppRegKey))
        {
            appKey.SetValue("InstallDir", installDir);
            appKey.SetValue("Version", Version);
        }

        using (var runKey = Registry.CurrentUser.CreateSubKey(RunRegKey))
        {
            runKey.SetValue("PPTBoardWatcher", "\"" + watcherExe + "\"");
        }

        using (var unKey = Registry.CurrentUser.CreateSubKey(UninstallRegKey))
        {
            unKey.SetValue("DisplayName", ProductName);
            unKey.SetValue("DisplayVersion", Version);
            unKey.SetValue("Publisher", Publisher);
            unKey.SetValue("InstallLocation", installDir);
            unKey.SetValue("UninstallString", "\"" + uninstallExe + "\"");
            unKey.SetValue("QuietUninstallString", "\"" + uninstallExe + "\" /S");
            unKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
            unKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        if (File.Exists(watcherExe))
        {
            report("Starting PPTBoardWatcher.exe...");
            Process.Start(new ProcessStartInfo
            {
                FileName = watcherExe,
                WorkingDirectory = installDir,
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }

        report("PPTBoard " + Version + " installed successfully.");
    }

    private static void StopExistingProcesses()
    {
        SignalEvent(WatcherExitEvent);
        SignalEvent(OverlayExitEvent);
        Thread.Sleep(600);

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
                            if (!p.WaitForExit(1500))
                                p.Kill();
                            p.WaitForExit(1000);
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }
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

    private static void CopyDirectoryOverwrite(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string file in Directory.GetFiles(src))
        {
            string destFile = Path.Combine(dst, Path.GetFileName(file));
            File.Copy(file, destFile, true);
        }
        foreach (string sub in Directory.GetDirectories(src))
        {
            string destSub = Path.Combine(dst, Path.GetFileName(sub));
            CopyDirectoryOverwrite(sub, destSub);
        }
    }

    private sealed class SetupForm : Form
    {
        private readonly string _installDir;
        private readonly Label _statusLabel;
        private readonly Button _installButton;
        private readonly Button _closeButton;
        private readonly ProgressBar _progress;

        public SetupForm(string installDir)
        {
            _installDir = installDir;
            Text = "PPTBoard " + Version + " 安装程序";
            Width = 460;
            Height = 220;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            var title = new Label
            {
                Text = "PPTBoard " + Version + "（放映浮层白板）",
                Font = new Font("Microsoft YaHei UI", 12, FontStyle.Bold),
                Left = 20, Top = 18, Width = 400, Height = 28
            };
            var desc = new Label
            {
                Text = "安装位置：" + _installDir + "\r\n无需管理员权限，安装后自动启动监听器。",
                Font = new Font("Microsoft YaHei UI", 9),
                Left = 20, Top = 52, Width = 410, Height = 40
            };
            _statusLabel = new Label
            {
                Text = "点击“安装”开始。",
                Font = new Font("Microsoft YaHei UI", 9),
                Left = 20, Top = 98, Width = 410, Height = 22
            };
            _progress = new ProgressBar
            {
                Left = 20, Top = 122, Width = 406, Height = 16,
                Style = ProgressBarStyle.Continuous
            };
            _installButton = new Button
            {
                Text = "安装",
                Left = 248, Top = 148, Width = 84, Height = 28
            };
            _closeButton = new Button
            {
                Text = "取消",
                Left = 342, Top = 148, Width = 84, Height = 28
            };

            _installButton.Click += OnInstallClick;
            _closeButton.Click += delegate { Close(); };

            Controls.Add(title);
            Controls.Add(desc);
            Controls.Add(_statusLabel);
            Controls.Add(_progress);
            Controls.Add(_installButton);
            Controls.Add(_closeButton);
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            _installButton.Enabled = false;
            _closeButton.Enabled = false;
            _progress.Style = ProgressBarStyle.Marquee;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Install(_installDir, msg =>
                    {
                        BeginInvoke((Action)(() => _statusLabel.Text = msg));
                    });
                    BeginInvoke((Action)(() =>
                    {
                        _progress.Style = ProgressBarStyle.Continuous;
                        _progress.Value = 100;
                        _statusLabel.Text = "安装完成。";
                        _closeButton.Text = "完成";
                        _closeButton.Enabled = true;
                    }));
                }
                catch (Exception ex)
                {
                    Log("ERROR: " + ex);
                    BeginInvoke((Action)(() =>
                    {
                        _progress.Style = ProgressBarStyle.Continuous;
                        _progress.Value = 0;
                        _statusLabel.Text = "安装失败：" + ex.Message;
                        _installButton.Enabled = true;
                        _closeButton.Enabled = true;
                    }));
                }
            });
        }
    }
}
