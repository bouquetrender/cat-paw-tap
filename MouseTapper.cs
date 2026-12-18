using System;
using System.Diagnostics;
using System.Threading;

namespace PawTap
{
    internal enum MouseState { Off, Countdown, Waiting, Running, Moved, GameClosed, Blocked, ReleaseFailed, Failed }

    internal interface IMouseTarget : IDisposable
    {
        bool GameOpen();
        bool Position(out int x, out int y);
        bool CanClick(int x, int y);
        bool Send(bool up);
    }

    // Nothing here moves the cursor. Every session has a single stationary point.
    internal sealed class MouseTapper : IDisposable
    {
        readonly IMouseTarget target;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Stopwatch countdown = new Stopwatch();
        Thread worker;
        int delay, x, y;
        long total;
        bool held;
        volatile MouseState state = MouseState.Off;
        public volatile int IntervalMs = 2000;
        public long Total { get { return Interlocked.Read(ref total); } }
        public int SecondsLeft { get { return Math.Max(0, (int)Math.Ceiling((delay-countdown.Elapsed.TotalMilliseconds)/1000.0)); } }
        public MouseState State { get { return state; } }
        public bool Enabled
        {
            get
            {
                MouseState s = state;
                return s == MouseState.Running || s == MouseState.Waiting || s == MouseState.Countdown;
            }
        }

        public MouseTapper(IMouseTarget target) { this.target = target; }

        // Start, Pause and Dispose are called only from the UI thread.
        public void Start(int delayMs)
        {
            Pause();
            if (held) return;
            delay = Math.Max(0, delayMs);
            if (delay == 0 && !target.Position(out x, out y))
            {
                state = MouseState.Blocked;
                return;
            }
            stop.Reset();
            countdown.Restart();
            state = delay > 0 ? MouseState.Countdown : MouseState.Waiting;
            worker = new Thread(Run) { IsBackground = true, Name = "PawTap.Mouse" };
            worker.Start();
        }

        public void Pause()
        {
            stop.Set();
            if (worker != null) worker.Join();
            worker = null;
            state = Release() ? MouseState.Off : MouseState.ReleaseFailed;
        }

        bool Release()
        {
            if (!held) return true;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (target.Send(true)) { held = false; return true; }
                Thread.Sleep(10);
            }
            return false;
        }

        bool StillHere()
        {
            int nowX, nowY;
            if (!target.Position(out nowX, out nowY))
            {
                state = MouseState.Blocked;
                return false;
            }
            if (x == nowX && y == nowY) return true;
            state = MouseState.Moved;
            return false;
        }

        void Run()
        {
            try
            {
                if (!target.GameOpen()) { state = MouseState.GameClosed; return; }
                if (delay > 0)
                {
                    if (stop.WaitOne(delay)) return;
                    if (!target.Position(out x, out y)) { state = MouseState.Blocked; return; }
                }
                var clock = Stopwatch.StartNew();
                long lastDown = -1;
                long safeSince = -1;
                while (!stop.WaitOne(0))
                {
                    if (!StillHere()) return;
                    if (!target.GameOpen()) { state = MouseState.GameClosed; return; }
                    if (!target.CanClick(x, y))
                    {
                        safeSince = -1;
                        state = MouseState.Waiting;
                        if (stop.WaitOne(60)) return;
                        continue;
                    }
                    long now = clock.ElapsedMilliseconds;
                    if (safeSince < 0) safeSince = now;
                    state = MouseState.Running;
                    int interval = Math.Min(600000, Math.Max(100, IntervalMs));
                    // First wait for a stable hit test. Never catch up after a missed slot.
                    long due = safeSince + 200;
                    if (lastDown >= 0) due = Math.Max(due, lastDown + interval);
                    if (now < due)
                    {
                        if (stop.WaitOne((int)Math.Min(50, due - now))) return;
                        continue;
                    }
                    if (!StillHere() || stop.WaitOne(0)) return;
                    if (!target.CanClick(x, y)) { safeSince = -1; continue; }
                    if (stop.WaitOne(0)) return;
                    if (!target.Send(false)) { state = MouseState.Blocked; return; }
                    held = true;
                    lastDown = clock.ElapsedMilliseconds;
                    try { stop.WaitOne(44); }
                    finally { if (!Release()) state = MouseState.ReleaseFailed; }
                    if (held) return;
                    Interlocked.Increment(ref total);
                }
            }
            catch (Exception) { state = MouseState.Failed; }
            finally { if (!Release()) state = MouseState.ReleaseFailed; }
        }

        public void Dispose()
        {
            Pause();
            target.Dispose();
            stop.Dispose();
        }
    }
}
