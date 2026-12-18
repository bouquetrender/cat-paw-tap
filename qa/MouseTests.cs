using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace PawTap
{
    // All coordinates, window conditions and button transitions live in memory.
    internal sealed class MockMouse : IMouseTarget
    {
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public readonly List<long> Times = new List<long>();
        public volatile bool Open = true, Readable = true, Covered, Busy, RejectDown, ThrowOnCheck;
        public volatile int X = -77, Y = 40, Reads, Checks, Attempts, Downs, Ups, RejectUps;
        public int FirstThread, LastX, LastY;
        public long FirstRead;
        public bool Held, Disposed, Unbalanced;

        public bool GameOpen() { return Open; }

        public bool Position(out int x, out int y)
        {
            if (Reads == 0)
            {
                FirstThread = Thread.CurrentThread.ManagedThreadId;
                FirstRead = Clock.ElapsedMilliseconds;
            }
            x = X;
            y = Y;
            Reads++;
            return Readable;
        }

        public bool CanClick(int x, int y)
        {
            if (ThrowOnCheck) throw new InvalidOperationException("mock failure");
            LastX = x;
            LastY = y;
            Checks++;
            return !Covered && !Busy;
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
            Check("F9 captures the point on the calling thread", (t, m) =>
            {
                t.Start(0);
                Assert(m.FirstThread == Thread.CurrentThread.ManagedThreadId, "asynchronous snapshot");
                Until(() => t.Total == 1, "first pair");
                t.Pause();
                Assert(m.LastX == -77 && m.LastY == 40, "wrong target");
                Assert(m.Times[0] - m.FirstRead >= 190 && m.Times[1] - m.Times[0] >= 35, "early click or release");
            });
            Check("countdown captures the new location after the delay", (t, m) =>
            {
                t.Start(300);
                Assert(t.Enabled && t.State == MouseState.Countdown && m.Reads == 0, "premature capture");
                m.X = 543;
                m.Y = -321;
                Until(() => t.Total == 1, "delayed pair");
                t.Pause();
                Assert(m.FirstRead >= 285 && m.Times[0] - m.FirstRead >= 190, "early capture or click");
                Assert(m.LastX == 543 && m.LastY == -321, "old location");
            });
            Check("cancel countdown", (t, m) =>
            {
                t.Start(250);
                t.Pause();
                Thread.Sleep(310);
                Assert(!t.Enabled && t.State == MouseState.Off && m.Reads == 0 && m.Attempts == 0, "late input");
            });
            Check("game closed before start or during a click", (t, m) =>
            {
                m.Open = false;
                t.Start(0);
                Until(() => t.State == MouseState.GameClosed, "no game");
                Assert(!t.Enabled && m.Attempts == 0, "unexpected click");
                m.Open = true;
                t.Start(0);
                Until(() => m.Downs == 1, "down");
                m.Open = false;
                Until(() => t.State == MouseState.GameClosed, "game exit");
                m.Open = true;
                Thread.Sleep(250);
                Assert(!t.Enabled && t.Total == 1 && m.Ups == 1, "resumed or held after exit");
            });
            Check("one pixel of movement stops even when covered", (t, m) =>
            {
                m.Covered = true;
                t.Start(0);
                Until(() => m.Checks > 0, "target check");
                m.X++;
                Until(() => t.State == MouseState.Moved, "horizontal movement");
                Assert(!t.Enabled && m.Attempts == 0, "click after move");
                m.Covered = false;
                t.Start(0);
                Until(() => m.Downs == 1, "restart");
                m.Y--;
                Until(() => t.State == MouseState.Moved, "vertical movement");
                Assert(!t.Enabled && m.Ups == 1 && t.Total == 1, "move did not stop");
            });
            Check("covered target waits and must stabilize again", (t, m) =>
            {
                t.IntervalMs = 100;
                t.Start(0);
                Until(() => t.State == MouseState.Running, "initial check");
                m.Covered = true;
                Until(() => t.State == MouseState.Waiting, "covered");
                Thread.Sleep(260);
                Assert(t.Enabled && m.Attempts == 0, "click while covered");
                long uncovered = m.Clock.ElapsedMilliseconds;
                m.Covered = false;
                Until(() => t.Total >= 1, "uncovered");
                t.Pause();
                Assert(m.Times[0] - uncovered >= 190, "unstable target");
            });
            Check("busy target suppresses clicks and recovers", (t, m) =>
            {
                m.Busy = true;
                t.Start(0);
                Until(() => m.Checks >= 5, "busy");
                Assert(t.State == MouseState.Waiting && m.Attempts == 0, "clicked while busy");
                m.Busy = false;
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
