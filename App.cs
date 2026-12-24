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
[assembly: AssemblyVersion("1.3.0.0")]

namespace PawTap
{
    internal sealed class Controller
    {
        const string WindowTitle = "猫爪连点 · Bongo Cat";
        const string DefaultNotice = "前台窗口也会收到按键，请避开常用快捷键。";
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
        readonly Shortcut keyboardHotkey = new Shortcut(876, TapKey.F8);
        readonly Shortcut mouseHotkey = new Shortcut(877, TapKey.F9);
        readonly DispatcherTimer shortcutTimer = new DispatcherTimer();
        long lastMouseTotal = -1;
        int lastSecond = -1;
        MouseState? lastMouseState;
        readonly Settings prefs = new Settings();
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly CheckBox auto;
        readonly TextBlock count;
        IntPtr hwnd;
        HwndSource source;
        bool sessionRegistered, saveError, disposed;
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
            auto.IsChecked = prefs.AutoStart;
            Apply(false);
            Part<Button>("ChooseKey").Click += delegate { EditKeys(false); };
            Part<Button>("Shortcuts").Click += delegate { EditKeys(true); };
            interval.SelectionChanged += delegate { if (interval.SelectedIndex >= 0) Apply(true); };
            Part<Button>("MouseToggle").Click += delegate { ToggleMouse(); };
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
                if (e.Key == Key.Escape && !interval.IsDropDownOpen && (tap.Enabled || mouse.Enabled))
                {
                    mouse.Pause(); tap.Pause(); Refresh(); e.Handled = true;
                }
            };
            view.SourceInitialized += OnReady;
            view.Loaded += delegate
            {
                if (prefs.AutoStart && Array.IndexOf(Environment.GetCommandLineArgs(), "--paused") < 0)
                    tap.Start();
                Refresh();
                timer.Start();
            };
            view.Closing += delegate { Cleanup(); };
            timer.Interval = TimeSpan.FromMilliseconds(85);
            timer.Tick += delegate { Refresh(); };
            shortcutTimer.Interval = TimeSpan.FromMilliseconds(12);
            shortcutTimer.Tick += delegate
            {
                if (keyboardHotkey.Pressed()) Toggle();
                if (mouseHotkey.Pressed()) ToggleMouse();
            };
        }

        void OnReady(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(view).Handle;
            source = HwndSource.FromHwnd(hwnd);
            source.AddHook(Messages);
            ComponentDispatcher.ThreadFilterMessage += FilterOwnKeys;
            sessionRegistered = WTSRegisterSessionNotification(hwnd, 0);
            BindShortcuts();
        }

        // Keep our own Esc, space, arrows, etc. out of WPF's keyboard navigation.
        static void FilterOwnKeys(ref MSG message, ref bool handled)
        {
            if (message.message >= 0x0100 && message.message <= 0x0109 && NativeInput.IsOwnKey)
                handled = true;
        }

        void UnbindShortcuts()
        {
            shortcutTimer.Stop();
            keyboardHotkey.Unbind(hwnd);
            mouseHotkey.Unbind(hwnd);
        }

        void BindShortcuts()
        {
            keyboardHotkey.Bind(hwnd, prefs.KeyboardHotkey, prefs.Key);
            mouseHotkey.Bind(hwnd, prefs.MouseHotkey, prefs.Key);
            if (keyboardHotkey.NeedsPolling || mouseHotkey.NeedsPolling) shortcutTimer.Start();
            Part<TextBlock>("Hotkey").Text = keyboardHotkey.Name;
            Part<TextBlock>("MouseHotkey").Text = mouseHotkey.Name;
            Part<Border>("Badge").Visibility = keyboardHotkey.Available ? Visibility.Visible : Visibility.Collapsed;
            Part<Border>("MouseBadge").Visibility = mouseHotkey.Available ? Visibility.Visible : Visibility.Collapsed;
            Part<Button>("MouseToggle").ToolTip = mouseHotkey.Available ?
                "点按钮或按 " + mouseHotkey.Name + " 后开始 3 秒倒计时，倒计时结束时直接点击指针下方。" :
                "快捷键不可用。点击后请在 3 秒内移到目标位置。";
            Part<Button>("Toggle").ToolTip = keyboardHotkey.Available ?
                "全局快捷键 " + keyboardHotkey.Name + "，最小化后也可用" :
                "全局快捷键不可用，请点击按钮";
            lastState = null;
            lastMouseState = null;
        }

        void EditKeys(bool shortcuts)
        {
            tap.Editing = true;
            if (mouse.Enabled) mouse.Pause();
            UnbindShortcuts();
            try
            {
                if (new KeyPicker(view, prefs).Edit(prefs, shortcuts)) Apply(true);
            }
            finally
            {
                if (!disposed) BindShortcuts();
                tap.Editing = false;
                Refresh();
            }
        }

        IntPtr Messages(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (disposed) return IntPtr.Zero;
            if (message == 0x0312 && keyboardHotkey.Matches(w))
            {
                handled = true;
                Toggle();
            }
            if (message == 0x0312 && mouseHotkey.Matches(w))
            {
                handled = true;
                ToggleMouse();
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
            prefs.AutoStart = auto.IsChecked == true;
            prefs.MouseIntervalMs = Settings.Intervals[interval.SelectedIndex];
            mouse.IntervalMs = prefs.MouseIntervalMs;
            tap.Key = prefs.Key;
            tap.Rate = prefs.Rate;
            Part<TextBlock>("KeyArt").Text = TapKey.Find(prefs.Key).Name;
            Part<TextBlock>("KeyName").Text = TapKey.Find(prefs.Key).Name;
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

        void ToggleMouse()
        {
            if (mouse.Enabled) mouse.Pause(); else mouse.Start(3000);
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
            string action = "3 秒后开始";
            string hint = mouseHotkey.Available ? "按 " + mouseHotkey.Name + " 后 3 秒内移到目标，开始后移动鼠标即停。" :
                "快捷键不可用。点按钮后 3 秒内移到目标，开始后移动即停。";
            string color = "#606C80";
            switch (state)
            {
                case MouseState.Countdown:
                    action = "取消倒计时";
                    hint = "请把指针移到目标并停住，" + Math.Max(1, seconds) + " 秒后点击。";
                    color = "#915606";
                    break;
                case MouseState.Waiting:
                    action = "停止等待";
                    hint = "请松开鼠标按键和修饰键，松开后将继续点击。";
                    color = "#915606";
                    break;
                case MouseState.Running:
                    action = "停止点击";
                    hint = "正在定点点击，移动鼠标" + (mouseHotkey.Available ? "或按 " + mouseHotkey.Name : "") + "即可停止。";
                    color = "#147151";
                    break;
                case MouseState.Moved:
                    hint = mouseHotkey.Available ? "鼠标已移动，点击已停。移到新位置按 " + mouseHotkey.Name + " 可重新开始。" :
                        "鼠标已移动，点击已停。请重新定位。";
                    break;
                case MouseState.ReleaseFailed:
                    hint = "松开鼠标失败，请手动按下并松开鼠标主键。";
                    color = "#A23426";
                    break;
                case MouseState.Blocked:
                case MouseState.Failed:
                    hint = "Windows 未接受鼠标操作，点击已停止。";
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
            if (!keyboardHotkey.Available) notice = "快捷键不可用，请点击按钮控制连点。";
            switch (state)
            {
                case TapStatus.Running:
                    status = "键盘连点中"; color = "#86E8BE"; break;
                case TapStatus.Waiting:
                    status = "等待 Bongo Cat 启动"; color = "#FFCF66";
                    notice = "键盘等待游戏启动，鼠标可单独使用。"; break;
                case TapStatus.GameClosed:
                    status = "键盘已暂停"; color = "#FFCF66";
                    notice = "游戏已关闭，鼠标连点需单独停止。"; break;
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
            UnbindShortcuts();
            ComponentDispatcher.ThreadFilterMessage -= FilterOwnKeys;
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
