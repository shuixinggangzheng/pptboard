using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PPTBoard.App.Host;
using PPTBoard.Core.Tools;

namespace PPTBoard.App.Tools;

public partial class RandomPickerWindow : OverlayWindow
{
    private readonly WinTtsSpeaker _tts = new();
    private readonly DispatcherTimer _rollTimer;
    private readonly List<int> _numberPool = [];
    private readonly List<string> _roster = [];
    private readonly List<string> _namePool = [];

    private bool _isNameMode;
    private int _maxNumber = 45;
    private int _rollTicksLeft;
    private string _targetDisplay = "?";
    private string _targetSpeech = "";

    private bool _draggingMouse;
    private int _dragTouchId = -1;
    private int _dragStylusId = -1;
    private Point _dragStartScreen;
    private Point _dragStartWindow;

    public RandomPickerWindow()
    {
        InitializeComponent();
        _rollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _rollTimer.Tick += OnRollTick;

        RefillNumberPool();
        LoadPersistedRoster();
        if (_roster.Count > 0)
            _isNameMode = true;

        HookDrag();
        HookFileDrop();
        UpdateUi();
    }

    public UIElement VisualRoot => Root;
    public int RosterCount => _roster.Count;
    public int RemainingPoolCount => _isNameMode ? _namePool.Count : _numberPool.Count;
    public bool IsNameMode => _isNameMode;
    public bool SuppressSpeechForTest
    {
        get => _tts.SuppressForTest;
        set => _tts.SuppressForTest = value;
    }

    /// <summary>
    /// Resets both number and name pools when entering/exiting a PPT slideshow session,
    /// ensuring a fresh, full, unbiased shuffle for every new presentation.
    /// </summary>
    public void ResetSessionPool()
    {
        _rollTimer.Stop();
        _tts.Stop();
        BtnPick.IsEnabled = true;
        RefillNumberPool();
        RefillNamePool();
        SetDisplay("?");
        UpdateUi();
    }

    protected override void OnClosed(EventArgs e)
    {
        _rollTimer.Stop();
        _tts.Dispose();
        base.OnClosed(e);
    }

    private static string RosterStoragePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PPTBoard", "roster.txt");

    public int ImportRosterFromFile(string path)
    {
        var names = RosterParser.ParseFile(path);
        return ApplyRoster(names, persist: true);
    }

    public int ApplyRoster(IReadOnlyList<string> names, bool persist = true)
    {
        if (names.Count == 0)
            return 0;

        _rollTimer.Stop();
        BtnPick.IsEnabled = true;
        _roster.Clear();
        _roster.AddRange(names);
        RefillNamePool();
        _isNameMode = true;
        SetDisplay("?");
        SubHintText.Text = $"已导入 {_roster.Count} 人（已去重、去家长后缀）";
        SubHintText.Visibility = Visibility.Visible;

        if (persist)
            SavePersistedRoster();

        UpdateUi();
        return _roster.Count;
    }

    private void LoadPersistedRoster()
    {
        try
        {
            string path = RosterStoragePath;
            if (!File.Exists(path))
                return;
            var names = RosterParser.ParseFile(path);
            if (names.Count > 0)
            {
                _roster.Clear();
                _roster.AddRange(names);
                RefillNamePool();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"load persisted roster failed: {ex.Message}");
        }
    }

    private void SavePersistedRoster()
    {
        try
        {
            string path = RosterStoragePath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllLines(path, _roster, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"save persisted roster failed: {ex.Message}");
        }
    }

    private void RefillNumberPool()
    {
        _numberPool.Clear();
        for (int i = 1; i <= _maxNumber; i++)
            _numberPool.Add(i);
        Shuffle(_numberPool);
    }

    private void RefillNamePool()
    {
        _namePool.Clear();
        _namePool.AddRange(_roster);
        Shuffle(_namePool);
    }

    private static void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private void SetDisplay(string text)
    {
        NumberDisplay.Text = text;
        if (!_isNameMode || text == "?")
        {
            NumberDisplay.FontSize = 50;
        }
        else
        {
            NumberDisplay.FontSize = text.Length switch
            {
                <= 3 => 44,
                4 => 36,
                <= 6 => 28,
                _ => 22
            };
        }
    }

    private void UpdateUi()
    {
        var blue = new SolidColorBrush(Color.FromRgb(0x1E, 0x88, 0xE5));
        var slate = new SolidColorBrush(Color.FromRgb(0x47, 0x54, 0x67));

        BtnModeNumber.Background = !_isNameMode ? blue : Brushes.Transparent;
        BtnModeNumber.Foreground = !_isNameMode ? Brushes.White : slate;
        BtnModeName.Background = _isNameMode ? blue : Brushes.Transparent;
        BtnModeName.Foreground = _isNameMode ? Brushes.White : slate;

        NumberControls.Visibility = _isNameMode ? Visibility.Collapsed : Visibility.Visible;
        NameControls.Visibility = _isNameMode ? Visibility.Visible : Visibility.Collapsed;

        RangeLabel.Text = $"1 ~ {_maxNumber}（剩余 {_numberPool.Count}）";
        RosterLabel.Text = _roster.Count > 0
            ? $"名单 {_roster.Count} 人（剩余 {_namePool.Count}）"
            : "未导入名单（拖入文件即可）";

        BtnPick.Content = _isNameMode ? "开始点名" : "开始抽号";

        if (!_isNameMode)
        {
            SubHintText.Visibility = Visibility.Collapsed;
        }
        else if (_roster.Count == 0)
        {
            SubHintText.Text = "支持直接拖入姓名表 (.txt / .csv / .xlsx)";
            SubHintText.Visibility = Visibility.Visible;
        }
    }

    private void OnNumberModeClick(object sender, RoutedEventArgs e)
    {
        if (_rollTimer.IsEnabled) return;
        _isNameMode = false;
        SetDisplay("?");
        UpdateUi();
    }

    private void OnNameModeClick(object sender, RoutedEventArgs e)
    {
        if (_rollTimer.IsEnabled) return;
        _isNameMode = true;
        SetDisplay("?");
        UpdateUi();
    }

    private void OnImportRosterClick(object sender, RoutedEventArgs e)
    {
        if (_rollTimer.IsEnabled) return;
        var dlg = new OpenFileDialog
        {
            Title = "选择班级姓名表",
            Filter = "姓名表 (*.txt;*.csv;*.xlsx;*.tsv)|*.txt;*.csv;*.xlsx;*.tsv|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            int count = ImportRosterFromFile(dlg.FileName);
            if (count == 0)
            {
                SubHintText.Text = "未识别到有效姓名，请检查文件内容";
                SubHintText.Visibility = Visibility.Visible;
            }
        }
    }

    private void OnRangeStepClick(object sender, RoutedEventArgs e)
    {
        if (_rollTimer.IsEnabled) return;
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int delta))
        {
            _maxNumber = Math.Clamp(_maxNumber + delta, 2, 200);
            RefillNumberPool();
            SetDisplay("?");
            UpdateUi();
        }
    }

    private void OnPickClick(object sender, RoutedEventArgs e)
    {
        if (_rollTimer.IsEnabled) return;

        if (_isNameMode)
        {
            if (_roster.Count == 0)
            {
                OnImportRosterClick(sender, e);
                return;
            }
            if (_namePool.Count == 0)
                RefillNamePool();

            int idx = RandomNumberGenerator.GetInt32(_namePool.Count);
            _targetDisplay = _namePool[idx];
            _targetSpeech = _targetDisplay;
            _namePool.RemoveAt(idx);
            SubHintText.Visibility = Visibility.Collapsed;
        }
        else
        {
            if (_numberPool.Count == 0)
                RefillNumberPool();

            int idx = RandomNumberGenerator.GetInt32(_numberPool.Count);
            int picked = _numberPool[idx];
            _targetDisplay = picked.ToString();
            _targetSpeech = $"{picked}号";
            _numberPool.RemoveAt(idx);
        }

        _rollTicksLeft = 18;
        BtnPick.IsEnabled = false;
        _rollTimer.Start();
    }

    private void OnRollTick(object? sender, EventArgs e)
    {
        _rollTicksLeft--;
        if (_rollTicksLeft <= 0)
        {
            _rollTimer.Stop();
            SetDisplay(_targetDisplay);
            BtnPick.IsEnabled = true;
            UpdateUi();
            // Interrupt previous speech (if any) and read the newly picked name/number via WinTTS.
            _tts.SpeakInterrupt(_targetSpeech);
            return;
        }

        if (_isNameMode && _roster.Count > 0)
            SetDisplay(_roster[RandomNumberGenerator.GetInt32(_roster.Count)]);
        else
            SetDisplay(RandomNumberGenerator.GetInt32(1, _maxNumber + 1).ToString());
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _rollTimer.Stop();
        _tts.Stop();
        BtnPick.IsEnabled = true;
        if (_isNameMode)
            RefillNamePool();
        else
            RefillNumberPool();
        SetDisplay("?");
        UpdateUi();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _rollTimer.Stop();
        _tts.Stop();
        BtnPick.IsEnabled = true;
        Hide();
    }

    private void HookFileDrop()
    {
        PreviewDragEnter += OnFileDragOver;
        PreviewDragOver += OnFileDragOver;
        PreviewDragLeave += (_, _) => DropOverlay.Visibility = Visibility.Collapsed;
        PreviewDrop += OnFileDrop;
    }

    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlay.Visibility = Visibility.Visible;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            int count = ImportRosterFromFile(files[0]);
            if (count == 0)
            {
                _isNameMode = true;
                SubHintText.Text = "未识别到有效姓名，支持 .txt / .csv / .xlsx";
                SubHintText.Visibility = Visibility.Visible;
                UpdateUi();
            }
            e.Handled = true;
        }
    }

    private static bool IsButtonAncestor(object? source)
    {
        var cur = source as DependencyObject;
        while (cur is not null)
        {
            if (cur is ButtonBase) return true;
            cur = cur is Visual ? VisualTreeHelper.GetParent(cur) : LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void HookDrag()
    {
        // Allow dragging from any non-button area on the card for effortless finger dragging on large screens.
        Root.MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null || IsButtonAncestor(e.OriginalSource)) return;
            _draggingMouse = true;
            _dragStartScreen = PointToScreen(e.GetPosition(this));
            _dragStartWindow = new Point(Left, Top);
            Root.CaptureMouse();
            e.Handled = true;
        };
        Root.MouseMove += (_, e) =>
        {
            if (!_draggingMouse || e.StylusDevice is not null) return;
            MoveByScreenPoint(PointToScreen(e.GetPosition(this)));
            e.Handled = true;
        };
        Root.MouseLeftButtonUp += (_, e) =>
        {
            if (!_draggingMouse) return;
            _draggingMouse = false;
            Root.ReleaseMouseCapture();
            e.Handled = true;
        };

        Root.TouchDown += (_, e) =>
        {
            if (IsButtonAncestor(e.OriginalSource) || _dragTouchId != -1) return;
            _dragTouchId = e.TouchDevice.Id;
            _dragStartScreen = PointToScreen(e.GetTouchPoint(this).Position);
            _dragStartWindow = new Point(Left, Top);
            Root.CaptureTouch(e.TouchDevice);
            e.Handled = true;
        };
        Root.TouchMove += (_, e) =>
        {
            if (e.TouchDevice.Id != _dragTouchId) return;
            MoveByScreenPoint(PointToScreen(e.GetTouchPoint(this).Position));
            e.Handled = true;
        };
        Root.TouchUp += (_, e) =>
        {
            if (e.TouchDevice.Id != _dragTouchId) return;
            _dragTouchId = -1;
            Root.ReleaseTouchCapture(e.TouchDevice);
            e.Handled = true;
        };
        Root.LostTouchCapture += (_, e) =>
        {
            if (e.TouchDevice.Id == _dragTouchId) _dragTouchId = -1;
        };

        Root.StylusDown += (_, e) =>
        {
            if (e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch || IsButtonAncestor(e.OriginalSource)) return;
            _dragStylusId = e.StylusDevice.Id;
            _dragStartScreen = PointToScreen(e.GetPosition(this));
            _dragStartWindow = new Point(Left, Top);
            Root.CaptureStylus();
            e.Handled = true;
        };
        Root.StylusMove += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            MoveByScreenPoint(PointToScreen(e.GetPosition(this)));
            e.Handled = true;
        };
        Root.StylusUp += (_, e) =>
        {
            if (e.StylusDevice.Id != _dragStylusId) return;
            _dragStylusId = -1;
            if (Root.IsStylusCaptured) Root.ReleaseStylusCapture();
            e.Handled = true;
        };
    }

    private void MoveByScreenPoint(Point currentScreen)
    {
        double dpiX = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double dpiY = VisualTreeHelper.GetDpi(this).DpiScaleY;
        Left = _dragStartWindow.X + (currentScreen.X - _dragStartScreen.X) / dpiX;
        Top = _dragStartWindow.Y + (currentScreen.Y - _dragStartScreen.Y) / dpiY;
    }
}