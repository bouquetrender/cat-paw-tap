using System;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: AssemblyTitle("猫爪连点")]
[assembly: AssemblyProduct("PawTap")]
[assembly: AssemblyDescription("用于 Bongo Cat 的键盘连点与鼠标定点点击工具")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace PawTap
{
    internal sealed class Settings
    {
        public int Key = 15, Rate = 5;
        public static readonly int[] Intervals = { 100, 200, 500, 1000, 2000, 3000, 5000,
            10000, 15000, 30000, 60000, 120000, 300000, 600000 };
        public int MouseIntervalMs = 2000;
        public bool AutoStart = true;
        readonly string file = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "PawTap", "options.ini");

        public void Read()
        {
            try
            {
                if (!File.Exists(file)) return;
                foreach (string line in File.ReadAllLines(file))
                {
                    string[] parts = line.Split('=');
                    if (parts.Length != 2) continue;
                    int n;
                    bool b;
                    if (parts[0] == "Key" && int.TryParse(parts[1], out n) && n >= 13 && n <= 24) Key = n;
                    if (parts[0] == "Rate" && int.TryParse(parts[1], out n) && n >= 1 && n <= 10) Rate = n;
                    if (parts[0] == "AutoStart" && bool.TryParse(parts[1], out b)) AutoStart = b;
                    if (parts[0] == "MouseIntervalMs" && int.TryParse(parts[1], out n)
                        && Array.IndexOf(Intervals, n) >= 0) MouseIntervalMs = n;
                }
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file, new string[] {
                    "Key=" + Key, "Rate=" + Rate, "AutoStart=" + AutoStart,
                    "MouseIntervalMs=" + MouseIntervalMs
                });
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    internal sealed class Controller
    {
        const int HotkeyId = 876, MouseHotkeyId = 877;
        const string WindowTitle = "猫爪连点 · Bongo Cat";
        const string DefaultNotice = "前台窗口也会收到按键，请避开常用快捷键。";
        const uint NoRepeat = 0x4000;
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int mode);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd, uint flags);
        [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);

        readonly Window view;
        readonly Tapper tap;
        readonly MouseTapper mouse;
        readonly ComboBox interval;
        bool mouseHotkey;
        long lastMouseTotal = -1;
        int lastSecond = -1;
        MouseState? lastMouseState;
        readonly Settings prefs = new Settings();
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly ComboBox keys;
        readonly CheckBox auto;
        readonly TextBlock count;
        IntPtr hwnd;
        HwndSource source;
        bool hasHotkey, sessionRegistered, saveError, disposed;
        long lastCount = -1;
        TapStatus? lastState;

        T Part<T>(string name) where T : class { return (T)view.FindName(name); }

        static Window CreateView()
        {
            Assembly assembly = typeof(Controller).Assembly;
            Window window;
            using (Stream xaml = assembly.GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(xaml);
            using (Stream icon = assembly.GetManifestResourceStream("paw.ico"))
            {
                var decoder = new IconBitmapDecoder(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                window.Icon = decoder.Frames[decoder.Frames.Count - 1];
                ((Image)window.FindName("Logo")).Source = window.Icon;
            }
            return window;
        }

        Controller(Tapper tapper, MouseTapper clicker)
        {
            tap = tapper;
            mouse = clicker;
            prefs.Read();
            view = CreateView();
            keys = Part<ComboBox>("KeyList");
            auto = Part<CheckBox>("AutoStart");
            count = Part<TextBlock>("Count");
            interval = Part<ComboBox>("MouseInterval");
            foreach (int ms in Settings.Intervals)
            {
                string text = ms >= 60000 ? (ms / 60000) + " 分钟" :
                    (ms / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " 秒";
                interval.Items.Add(text + " / 次");
            }
            interval.SelectedIndex = Array.IndexOf(Settings.Intervals, prefs.MouseIntervalMs);
            for (int k = 13; k <= 24; k++) keys.Items.Add("F" + k);
            keys.SelectedIndex = prefs.Key - 13;
            auto.IsChecked = prefs.AutoStart;
            Apply(false);
            keys.SelectionChanged += delegate { if (keys.SelectedIndex >= 0) Apply(true); };
            interval.SelectionChanged += delegate { if (interval.SelectedIndex >= 0) Apply(true); };
            Part<Button>("MouseToggle").Click += delegate { ToggleMouse(3000); };
            auto.Click += delegate { Apply(true); };
            Part<Button>("Less").Click += delegate { Adjust(-1); };
            Part<Button>("More").Click += delegate { Adjust(1); };
            Part<Button>("Toggle").Click += delegate { Toggle(); };
            Part<Button>("Quit").Click += delegate { view.Close(); };
            Part<Button>("Minimize").Click += delegate { view.WindowState = WindowState.Minimized; };
            Part<Grid>("TitleBar").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.LeftButton == MouseButtonState.Pressed) view.DragMove();
            };
            view.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape && !keys.IsDropDownOpen && !interval.IsDropDownOpen && (tap.Enabled || mouse.Enabled))
                {
                    mouse.Pause(); tap.Pause(); Refresh(); e.Handled = true;
                }
            };
            view.SourceInitialized += OnReady;
            view.Loaded += delegate
            {
                if (prefs.AutoStart) tap.Start();
                Refresh();
                timer.Start();
            };
            view.Closing += delegate { Cleanup(); };
            timer.Interval = TimeSpan.FromMilliseconds(85);
            timer.Tick += delegate { Refresh(); };
        }

        void OnReady(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(view).Handle;
            source = HwndSource.FromHwnd(hwnd);
            source.AddHook(Messages);
            sessionRegistered = WTSRegisterSessionNotification(hwnd, 0);
            mouseHotkey = RegisterHotKey(hwnd, MouseHotkeyId, NoRepeat, 0x78);
            if (!mouseHotkey) Part<Border>("MouseBadge").Visibility = Visibility.Collapsed;
            Part<Button>("MouseToggle").ToolTip = mouseHotkey ?
                "点按钮后有 3 秒移动到目标。也可以在目标位置按 F9 立即定位。" :
                "F9 已被占用。点击后请在 3 秒内移到目标位置。";
            hasHotkey = RegisterHotKey(hwnd, HotkeyId, NoRepeat, 0x77);
            if (!hasHotkey)
            {
                hasHotkey = RegisterHotKey(hwnd, HotkeyId, NoRepeat | 3, 0x77);
                if (hasHotkey) Part<TextBlock>("Hotkey").Text = "Ctrl + Alt + F8";
                else Part<Border>("Badge").Visibility = Visibility.Collapsed;
            }
            Part<Button>("Toggle").ToolTip = hasHotkey ?
                "全局快捷键 " + Part<TextBlock>("Hotkey").Text + "，最小化后也可用" :
                "全局快捷键已被占用，请点击按钮";
        }

        IntPtr Messages(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (disposed) return IntPtr.Zero;
            if (message == 0x0312 && w.ToInt32() == HotkeyId)
            {
                handled = true;
                Toggle();
            }
            if (message == 0x0312 && w.ToInt32() == MouseHotkeyId)
            {
                handled = true;
                ToggleMouse(0);
            }
            // Suspend, session lock and logoff are stop points, never auto-resume.
            if ((message == 0x0218 && w.ToInt32() == 4) ||
                (message == 0x02B1 && (w.ToInt32() == 7 || w.ToInt32() == 6 ||
                w.ToInt32() == 2 || w.ToInt32() == 4)) ||
                message == 0x0011)
            {
                mouse.Pause();
                tap.Pause();
                Refresh();
            }
            if (message == 0x007E && mouse.Enabled) // WM_DISPLAYCHANGE
            {
                mouse.Pause();
                Refresh();
            }
            return IntPtr.Zero;
        }

        void Adjust(int step)
        {
            prefs.Rate = Math.Min(10, Math.Max(1, prefs.Rate + step));
            Apply(true);
        }

        void Apply(bool save)
        {
            prefs.Key = keys.SelectedIndex + 13;
            prefs.AutoStart = auto.IsChecked == true;
            prefs.MouseIntervalMs = Settings.Intervals[interval.SelectedIndex];
            mouse.IntervalMs = prefs.MouseIntervalMs;
            tap.Key = prefs.Key;
            tap.Rate = prefs.Rate;
            Part<TextBlock>("KeyArt").Text = "F" + prefs.Key;
            Part<TextBlock>("Rate").Text = prefs.Rate.ToString();
            Part<Button>("Less").IsEnabled = prefs.Rate > 1;
            Part<Button>("More").IsEnabled = prefs.Rate < 10;
            if (save)
            {
                saveError = !prefs.Save();
                lastState = null;
                Refresh();
            }
        }

        void Toggle()
        {
            if (tap.Enabled) tap.Pause(); else tap.Start();
            Refresh();
        }

        void ToggleMouse(int delayMs)
        {
            if (mouse.Enabled) mouse.Pause(); else mouse.Start(delayMs);
            Refresh();
        }

        void RefreshMouse()
        {
            MouseState state = mouse.State;
            long total = mouse.Total;
            if (total != lastMouseTotal)
            {
                Part<TextBlock>("MouseTotal").Text = "已点击 " + total.ToString("N0", CultureInfo.InvariantCulture) + " 次";
                lastMouseTotal = total;
            }
            int seconds = state == MouseState.Countdown ? mouse.SecondsLeft : 0;
            if (state == lastMouseState && seconds == lastSecond) return;
            lastMouseState = state;
            lastSecond = seconds;
            string action = "3 秒后定位";
            string hint = mouseHotkey ? "鼠标停在物品处按 F9 开始，移动鼠标即停。" :
                "F9 已占用。点按钮后 3 秒内移到物品处，移动即停。";
            string color = "#606C80";
            switch (state)
            {
                case MouseState.Countdown:
                    action = "取消定位";
                    hint = "请把指针移到物品处并停住，" + seconds + " 秒后定位。";
                    color = "#915606";
                    break;
                case MouseState.Waiting:
                    action = "停止等待";
                    hint = "正在等待此处可点击的 Bongo Cat 窗口，移动即停。";
                    color = "#915606";
                    break;
                case MouseState.Running:
                    action = "停止点击";
                    hint = "正在定点点击，移动鼠标" + (mouseHotkey ? "或按 F9" : "") + "即可停止。";
                    color = "#147151";
                    break;
                case MouseState.Moved:
                    hint = mouseHotkey ? "鼠标已移动，点击已停。移到新位置按 F9 可重新开始。" :
                        "鼠标已移动，点击已停。请重新定位。";
                    break;
                case MouseState.GameClosed:
                    hint = "未检测到 Bongo Cat。请打开游戏后重新定位。";
                    break;
                case MouseState.ReleaseFailed:
                    hint = "松开鼠标失败，请手动按下并松开鼠标主键。";
                    color = "#A23426";
                    break;
                case MouseState.Blocked:
                case MouseState.Failed:
                    hint = "鼠标操作受限，点击已停止。请回到游戏后重新定位。";
                    color = "#A23426";
                    break;
            }
            Part<TextBlock>("MouseAction").Text = action;
            Part<TextBlock>("MouseHint").Text = hint;
            Part<TextBlock>("MouseHint").Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(color);
            AutomationProperties.SetName(Part<Button>("MouseToggle"), action);
        }

        void Refresh()
        {
            RefreshMouse();
            TapStatus state = tap.State;
            long total = tap.Total;
            if (total != lastCount)
            {
                count.Text = total.ToString("N0", CultureInfo.InvariantCulture);
                lastCount = total;
            }
            if (lastState == state) return;
            lastState = state;
            string status = "键盘已暂停", color = "#CED7EA";
            string notice = DefaultNotice;
            if (saveError) notice = "设置无法保存。当前调整仅在本次运行中有效。";
            if (!hasHotkey) notice = "快捷键已被占用，请点击按钮控制连点。";
            switch (state)
            {
                case TapStatus.Running:
                    status = "键盘连点中"; color = "#86E8BE"; break;
                case TapStatus.Waiting:
                    status = "等待 Bongo Cat 启动"; color = "#FFCF66";
                    notice = "请先打开 Bongo Cat，检测到游戏后会自动开始。"; break;
                case TapStatus.GameClosed:
                    status = "游戏已关闭"; color = "#FFCF66";
                    notice = "已停止发送。重新打开 Bongo Cat 后可继续。"; break;
                case TapStatus.Blocked:
                    status = "按键受限"; color = "#FFAC99";
                    notice = "Windows 未接受按键。请切回普通窗口后重试。"; break;
                case TapStatus.ReleaseFailed:
                    status = "已停止"; color = "#FFAC99";
                    notice = "按键未能松开，请切回此窗口后点击重试。"; break;
                case TapStatus.Failed:
                    status = "连点中断"; color = "#FFAC99";
                    notice = "无法检测游戏或发送按键，请检查游戏是否运行。"; break;
            }
            SolidColorBrush brush = (SolidColorBrush)new BrushConverter().ConvertFromString(color);
            Part<TextBlock>("Status").Text = status;
            Part<TextBlock>("Status").Foreground = brush;
            Part<System.Windows.Shapes.Ellipse>("Lamp").Fill = brush;
            Part<TextBlock>("Notice").Text = notice;
            bool active = state == TapStatus.Running || state == TapStatus.Waiting;
            string action = active ? (state == TapStatus.Waiting ? "取消等待" : "暂停敲键") :
                (state == TapStatus.Paused ? (total == 0 ? "开始敲键" : "继续敲键") :
                (state == TapStatus.GameClosed ? "继续敲键" : "重试"));
            Part<TextBlock>("ActionText").Text = action;
            AutomationProperties.SetName(Part<Button>("Toggle"), action);
            Part<System.Windows.Shapes.Path>("ActionIcon").Data = Geometry.Parse(
                active ? "M0 0 H5 V15 H0 Z M9 0 H14 V15 H9 Z" : "M1 0 L14 7.5 L1 15 Z");
        }

        void Cleanup()
        {
            if (disposed) return;
            disposed = true;
            timer.Stop();
            mouse.Pause();
            tap.Pause();
            if (mouseHotkey) UnregisterHotKey(hwnd, MouseHotkeyId);
            if (hasHotkey) UnregisterHotKey(hwnd, HotkeyId);
            if (sessionRegistered) WTSUnRegisterSessionNotification(hwnd);
            if (source != null && !source.IsDisposed) source.RemoveHook(Messages);
        }

        [STAThread]
        static void Main()
        {
            bool first;
            using (var single = new Mutex(false, @"Local\PawTap_1C1059D8_A456_47DA_AE29", out first))
            {
                if (!first)
                {
                    IntPtr current = FindWindow(null, WindowTitle);
                    if (current != IntPtr.Zero)
                    {
                        if (IsIconic(current)) ShowWindowAsync(current, 9);
                        SetForegroundWindow(current);
                    }
                    return;
                }
                try
                {
                    using (Tapper tap = new Tapper())
                    using (MouseTapper mouse = new MouseTapper(new MouseTarget()))
                    {
                        var app = new Application();
                        var ui = new Controller(tap, mouse);
                        try { app.Run(ui.view); }
                        finally { ui.Cleanup(); }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("启动或运行失败，连点已停止。\n" + ex.GetBaseException().Message,
                        WindowTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
    }
}
