using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace PawTap
{
    // Both input types share the native INPUT layout. No keyboard hook is installed.
    internal static class NativeInput
    {
        [StructLayout(LayoutKind.Sequential)]
        struct KeyData
        {
            public ushort vk, scan;
            public uint flags, time;
            public UIntPtr extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MouseData
        {
            public int x, y;
            public uint data, flags, time;
            public UIntPtr extra;
        }

        [StructLayout(LayoutKind.Explicit)]
        struct InputData
        {
            [FieldOffset(0)] public KeyData key;
            [FieldOffset(0)] public MouseData mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Input
        {
            public uint type;
            public InputData data;
        }

        [DllImport("user32.dll", SetLastError=true)]
        static extern uint SendInput(uint count, ref Input input, int size);
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")]
        static extern uint MapVirtualKey(uint code, uint kind);
        [DllImport("user32.dll")]
        static extern IntPtr GetMessageExtraInfo();
        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        static readonly int InputSize = Marshal.SizeOf(typeof(Input));
        const int PawTapTag = 0x50544150;
        public static bool IsOwnKey { get { return GetMessageExtraInfo() == new IntPtr(PawTapTag); } }

        public static bool SendKey(int key, bool up)
        {
            TapKey selected = TapKey.Find(key);
            if (selected == null) return false;
            Input input = new Input();
            input.type = 1;    // INPUT_KEYBOARD
            input.data.key.vk = (ushort)selected.Vk;
            input.data.key.scan = (ushort)MapVirtualKey(input.data.key.vk, 0);
            input.data.key.flags = (selected.Extended ? 1U : 0U) | (up ? 2U : 0U);
            input.data.key.extra = new UIntPtr(PawTapTag);
            return SendInput(1, ref input, InputSize) == 1;
        }

        public static bool SendPrimary(bool up, bool swapped)
        {
            Input input = new Input();
            input.type = 0;    // INPUT_MOUSE, no movement
            input.data.mouse.flags = swapped ? (up ? 16U : 8U) : (up ? 4U : 2U);
            return SendInput(1, ref input, InputSize) == 1;
        }

        public static bool Down(int key) { return GetAsyncKeyState(key) < 0; }

        public static bool ModifierDown()
        {
            return Down(0x10) || Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C);
        }
    }

    internal static class Keyboard
    {
        public static bool Send(int key, bool up) { return NativeInput.SendKey(key, up); }
        public static bool Busy(int key)
        {
            TapKey selected = TapKey.Find(key);
            return NativeInput.ModifierDown() || (selected != null && NativeInput.Down(selected.Vk));
        }
    }

    internal sealed class Game : IDisposable
    {
        readonly int session;
        Process target;

        public Game()
        {
            using (Process current = Process.GetCurrentProcess()) session = current.SessionId;
        }

        public bool IsOpen()
        {
            if (target != null)
            {
                try { if (!target.HasExited) return true; }
                catch (InvalidOperationException) {}
                catch (System.ComponentModel.Win32Exception) {}
                Dispose();
            }
            Process[] matches = Process.GetProcessesByName("BongoCat");
            foreach (Process item in matches)
            {
                try
                {
                    if (target == null && item.SessionId == session)
                    {
                        target = item;
                        continue;
                    }
                }
                catch (InvalidOperationException) {}
                catch (System.ComponentModel.Win32Exception) {}
                item.Dispose();
            }
            return target != null;
        }

        public void Dispose()
        {
            if (target != null) target.Dispose();
            target = null;
        }
    }

    internal enum TapStatus { Paused, Waiting, Running, GameClosed, Blocked, ReleaseFailed, Failed }

    internal sealed class Tapper : IDisposable
    {
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Thread worker;
        long total;
        volatile TapStatus state = TapStatus.Paused;
        volatile int pendingRelease;
        public volatile int Key = TapKey.F15;
        public volatile bool Editing;
        public volatile int Rate = 5;
        public long Total { get { return Interlocked.Read(ref total); } }
        public TapStatus State { get { return state; } }
        public bool Enabled { get { return state == TapStatus.Running || state == TapStatus.Waiting; } }

        // Start, Pause and Dispose are owned by the UI thread.
        public void Start()
        {
            Pause();
            if (pendingRelease != 0) return;
            stop.Reset();
            state = TapStatus.Waiting;
            worker = new Thread(Run);
            worker.IsBackground = true;
            worker.Name = "PawTap";
            worker.Start();
        }

        public void Pause()
        {
            stop.Set();
            if (worker != null) worker.Join();
            worker = null;
            state = ReleaseKey() ? TapStatus.Paused : TapStatus.ReleaseFailed;
        }

        bool ReleaseKey()
        {
            int key = pendingRelease;
            if (key == 0) return true;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (Keyboard.Send(key, true))
                {
                    pendingRelease = 0;
                    return true;
                }
                Thread.Sleep(10);
            }
            return false;
        }

        void Run()
        {
            try
            {
                using (Game game = new Game())
                {
                    while (!stop.WaitOne(0) && !game.IsOpen())
                        if (stop.WaitOne(1000)) return;
                    if (stop.WaitOne(0)) return;
                    state = TapStatus.Running;
                    Stopwatch clock = Stopwatch.StartNew();
                    double next = 0;
                    while (!stop.WaitOne(0))
                    {
                        if (!game.IsOpen()) { state = TapStatus.GameClosed; return; }
                        int key = Key;
                        double period = 1000.0 / Math.Max(1, Math.Min(10, Rate));
                        // Keep a steady cadence. Never replay a backlog after a stall.
                        double start = clock.Elapsed.TotalMilliseconds;
                        if (start - next > 20) next = start;
                        next += period;
                        if (Editing || Keyboard.Busy(key))
                        {
                            if (stop.WaitOne(60)) return;
                            next = clock.Elapsed.TotalMilliseconds;
                            continue;
                        }
                        if (stop.WaitOne(0)) return;
                        if (!Keyboard.Send(key, false)) { state = TapStatus.Blocked; return; }
                        pendingRelease = key;
                        try
                        {
                            // Leave both transitions visible to programs that poll key state.
                            // 44 ms still spans two 16 ms polls and fits within three
                            // ordinary Windows timer ticks at the fastest setting.
                            stop.WaitOne((int)Math.Min(65, period * 0.44));
                        }
                        finally
                        {
                            if (!ReleaseKey()) state = TapStatus.ReleaseFailed;
                        }
                        if (pendingRelease != 0) return;
                        Interlocked.Increment(ref total);
                        int delay = Math.Max(36, (int)Math.Ceiling(next - clock.Elapsed.TotalMilliseconds));
                        if (stop.WaitOne(delay)) return;
                    }
                }
            }
            catch (Exception) { state = TapStatus.Failed; }
            finally
            {
                if (!ReleaseKey()) state = TapStatus.ReleaseFailed;
            }
        }

        public void Dispose()
        {
            Pause();
            stop.Dispose();
        }
    }
}
