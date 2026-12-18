using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace PawTap
{
    // All coordinates, input states and button transitions live in memory.
    internal sealed class MockMouse : IMouseTarget
    {
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public readonly List<long> Times = new List<long>();
        public volatile bool Readable = true, PhysicalInput, RejectDown, ThrowOnCheck;
        public volatile int X = -77, Y = 40, Reads, Checks, Attempts, Downs, Ups, RejectUps;
        public int FirstThread, FirstX, FirstY;
        public long FirstRead;
        public bool Held, Disposed, Unbalanced;

        public bool Position(out int x, out int y)
        {
            x = X;
            y = Y;
            if (Reads == 0)
            {
                FirstThread = Thread.CurrentThread.ManagedThreadId;
                FirstRead = Clock.ElapsedMilliseconds;
                FirstX = x;
                FirstY = y;
            }
            Reads++;
            return Readable;
        }

        public bool Busy()
        {
            if (ThrowOnCheck) throw new InvalidOperationException("mock failure");
            Checks++;
            return PhysicalInput;
        }

        public bool Send(bool up)
        {
            Attempts++;
            if (Held != up || Disposed) Unbalanced = true;
            if (!up && RejectDown) return false;
            if (up && RejectUps > 0) { RejectUps--; return false; }
            Held = !up;
            Times.Add(Clock.ElapsedMilliseconds);
            if (up) Ups++; else Downs++;
            return true;
        }

        public void Dispose() { Disposed = true; }
    }

    internal static class MouseTests
    {
        static int failed;

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static void Until(Func<bool> ready, string condition)
        {
            var timer = Stopwatch.StartNew();
            while (!ready())
            {
                Assert(timer.ElapsedMilliseconds < 3000, "timeout: " + condition);
                Thread.Sleep(2);
            }
        }

        static void Check(string title, Action<MouseTapper, MockMouse> test)
        {
            var m = new MockMouse();
            try
            {
                using (var t = new MouseTapper(m)) test(t, m);
                Assert(m.Disposed && !m.Held && !m.Unbalanced && m.Downs == m.Ups, "unsafe button sequence");
                Console.WriteLine("PASS  {0} ({1} pairs)", title, m.Ups);
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine("FAIL  {0}: {1}", title, e.Message);
            }
        }

        static int Main()
        {
            Check("zero delay captures on the calling thread and clicks immediately", (t, m) =>
            {
                t.Start(0);
                Assert(m.FirstThread == Thread.CurrentThread.ManagedThreadId, "asynchronous snapshot");
                Until(() => t.Total == 1, "first pair");
                t.Pause();
                Assert(m.FirstX == -77 && m.FirstY == 40, "wrong target");
                Assert(m.Times[0] - m.FirstRead < 150 && m.Times[1] - m.Times[0] >= 35, "delayed click or early release");
            });
            Check("countdown captures the new location after the delay", (t, m) =>
            {
                t.Start(300);
                Assert(t.Enabled && t.State == MouseState.Countdown && m.Reads == 0, "premature capture");
                m.X = 543;
                Thread.Sleep(120);
                Assert(m.Reads == 0 && m.Attempts == 0, "input during countdown");
                m.Y = -321;
                Until(() => t.Total == 1, "delayed pair");
                t.Pause();
                Assert(m.FirstThread != Thread.CurrentThread.ManagedThreadId, "countdown blocked caller");
                Assert(m.FirstRead >= 285 && m.Times[0] - m.FirstRead < 150, "early capture or delayed click");
                Assert(m.FirstX == 543 && m.FirstY == -321, "old location");
            });
            Check("cancel countdown", (t, m) =>
            {
                t.Start(250);
                t.Pause();
                Thread.Sleep(310);
                Assert(!t.Enabled && t.State == MouseState.Off && m.Reads == 0 && m.Attempts == 0, "late input");
            });
            Check("repeat at arbitrary coordinates without game or window data", (t, m) =>
            {
                m.X = -1536;
                m.Y = -720;
                t.IntervalMs = 100;
                t.Start(0);
                Until(() => t.Total >= 3, "unrestricted clicks");
                Assert(t.Enabled && t.State == MouseState.Running, "unexpected stop");
                t.Pause();
                Assert(m.X == -1536 && m.Y == -720 && t.Total == m.Ups, "wrong point or count");
            });
            Check("one pixel of movement stops even while waiting", (t, m) =>
            {
                m.PhysicalInput = true;
                t.Start(0);
                Until(() => m.Checks > 0, "target check");
                m.X++;
                Until(() => t.State == MouseState.Moved, "horizontal movement");
                Assert(!t.Enabled && m.Attempts == 0, "click after move");
                m.PhysicalInput = false;
                t.Start(0);
                Until(() => m.Downs == 1, "restart");
                m.Y--;
                Until(() => t.State == MouseState.Moved, "vertical movement");
                Assert(!t.Enabled && m.Ups == 1 && t.Total == 1, "move did not stop");
            });
            Check("busy input during a click permits release but skips repeats", (t, m) =>
            {
                t.IntervalMs = 200;
                t.Start(0);
                Until(() => m.Downs == 1, "down");
                m.PhysicalInput = true;
                Until(() => t.State == MouseState.Waiting, "busy");
                Thread.Sleep(260);
                Assert(t.Enabled && m.Ups == 1 && m.Attempts == 2, "wrong button sequence while busy");
                m.PhysicalInput = false;
                Until(() => t.Total >= 2, "idle again");
            });
            Check("busy target suppresses clicks and recovers", (t, m) =>
            {
                m.PhysicalInput = true;
                t.Start(0);
                Until(() => m.Checks >= 5, "busy");
                Assert(t.State == MouseState.Waiting && m.Attempts == 0, "clicked while busy");
                m.PhysicalInput = false;
                Until(() => t.Total == 1, "idle");
            });
            Check("shorten and lengthen the live interval", (t, m) =>
            {
                t.IntervalMs = 600000;
                t.Start(0);
                Until(() => t.Total == 1, "first click");
                Thread.Sleep(175);
                Assert(m.Downs == 1, "long interval ignored");
                t.IntervalMs = 100;
                Until(() => m.Downs >= 3, "short interval");
                t.IntervalMs = 400;
                Until(() => t.Total >= 4, "longer interval");
                t.Pause();
                var ts = m.Times;
                long quick = ts[4] - ts[2], slow = ts[6] - ts[4];
                Console.WriteLine("      measured intervals {0} ms and {1} ms", quick, slow);
                Assert(quick >= 90 && quick < 275 && slow >= 385, "interval update");
                Assert(t.Total == m.Ups, "count mismatch");
            });
            Check("pause mid-press, no clicks until restart, dispose mid-press", (t, m) =>
            {
                t.IntervalMs = 100;
                t.Start(0);
                Until(() => m.Downs == 1, "first down");
                t.Pause();
                Assert(!t.Enabled && t.State == MouseState.Off && !m.Held && t.Total == 1, "pause");
                Thread.Sleep(280);
                Assert(m.Attempts == 2, "input after pause");
                t.Start(0);
                Until(() => m.Downs == 2, "second down");
            });
            Check("unreadable position at launch or during tracking", (t, m) =>
            {
                m.Readable = false;
                t.Start(0);
                Assert(t.State == MouseState.Blocked && !t.Enabled, "start was not blocked");
                m.Readable = true;
                m.PhysicalInput = true;
                t.Start(0);
                Until(() => m.Checks > 0, "tracking");
                m.Readable = false;
                Until(() => t.State == MouseState.Blocked, "tracking loss");
                Assert(!t.Enabled && m.Attempts == 0, "unsafe input");
            });
            Check("rejected down stops without sending up", (t, m) =>
            {
                m.RejectDown = true;
                t.Start(0);
                Until(() => t.State == MouseState.Blocked, "rejected down");
                Assert(!t.Enabled && m.Attempts == 1 && t.Total == 0, "wrong rejection handling");
                m.RejectDown = false;
                t.Start(0);
                Until(() => t.Total == 1, "retry");
            });
            Check("transient release failure", (t, m) =>
            {
                m.RejectUps = 2;
                t.Start(0);
                Until(() => t.Total == 1, "release retry");
                Assert(m.Attempts == 4 && m.Ups == 1, "wrong retry count");
            });
            Check("unreleased button blocks restart until recovery", (t, m) =>
            {
                m.RejectUps = 100;
                t.Start(0);
                Until(() => t.State == MouseState.ReleaseFailed, "release failure");
                t.Start(0);
                Assert(!t.Enabled && t.State == MouseState.ReleaseFailed && m.Downs == 1 && t.Total == 0, "new down while held");
                m.RejectUps = 0;
                t.Start(0);
                Until(() => t.Total == 1, "release recovery");
                Assert(m.Downs == 2 && m.Ups == 2, "missing release");
            });
            Check("unexpected adapter exception", (t, m) =>
            {
                m.ThrowOnCheck = true;
                t.Start(0);
                Until(() => t.State == MouseState.Failed, "exception handling");
                Assert(!t.Enabled && m.Attempts == 0, "failed worker sent input");
            });
            Console.WriteLine("Failures: " + failed);
            return failed;
        }
    }
}
