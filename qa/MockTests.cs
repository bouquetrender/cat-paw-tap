using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace PawTap
{
    internal sealed class Game : IDisposable
    {
        public static volatile bool Running, Error;
        public static int Checks;
        public bool IsOpen()
        {
            Interlocked.Increment(ref Checks);
            if (Error) throw new InvalidOperationException("test");
            return Running;
        }
        public void Dispose() {}
    }

    internal static class Keyboard
    {
        public static volatile bool Modified, DenyDown;
        public static int DenyUp, Down, Up, Attempts, BusyChecks;
        public static int HeldKey;
        public static string Problem;
        public static List<int> Events = new List<int>();
        public static List<double> Times = new List<double>();
        public static Stopwatch Clock = Stopwatch.StartNew();
        public static void Reset()
        {
            Modified = DenyDown = Game.Error = false;
            Game.Running = true;
            Game.Checks = DenyUp = Down = Up = Attempts = BusyChecks = HeldKey = 0;
            Problem = "";
            Events.Clear();
            Times.Clear();
            Clock.Restart();
        }
        public static bool Busy(int key)
        {
            Interlocked.Increment(ref BusyChecks);
            return Modified;
        }
        public static bool Send(int key, bool up)
        {
            lock(Events)
            {
                Attempts++;
                if (!up && DenyDown) return false;
                if (up && DenyUp > 0) { DenyUp--; return false; }
                if (key < 13 || key > 24) Problem = "unexpected key";
                if (up ? HeldKey != key : HeldKey != 0) Problem = "unbalanced stream";
                HeldKey = up ? 0 : key;
                Events.Add(up ? -key : key);
                Times.Add(Clock.Elapsed.TotalMilliseconds);
                if (up) Interlocked.Increment(ref Up); else Interlocked.Increment(ref Down);
                return true;
            }
        }
    }

    internal static class MockTests
    {
        static int failed;
        static void Assert(bool condition, string msg)
        {
            if (!condition) throw new Exception(msg);
        }
        static void Until(Func<bool> ready, string condition, int timeout=3000)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!ready())
            {
                Assert(watch.ElapsedMilliseconds < timeout, "timed out: " + condition);
                Thread.Sleep(1);
            }
        }
        static void Check(string title, Action<Tapper> test)
        {
            Keyboard.Reset();
            try
            {
                using (Tapper t = new Tapper()) test(t);
                Assert(Keyboard.Problem == "", Keyboard.Problem);
                Assert(Keyboard.Down == Keyboard.Up && Keyboard.HeldKey==0, "stuck key");
                Console.WriteLine("PASS  {0} ({1} pairs)", title, Keyboard.Up);
            }
            catch(Exception e)
            {
                failed++;
                Console.WriteLine("FAIL  {0}: {1}", title, e.Message);
            }
        }
        static void Cadence(int rate, int pairs)
        {
            Check(rate + "/s", t =>
            {
                t.Rate = rate;
                t.Start();
                Until(() => t.Total >= pairs, "cadence", 5000);
                t.Pause();
                double mean = (Keyboard.Times[2*pairs-2]-Keyboard.Times[0])/(pairs-1);
                Console.WriteLine("      measured mean period {0:F1} ms", mean);
                Assert(Math.Abs(mean - 1000.0/rate) <= 25, "cadence");
                Assert(t.Total == Keyboard.Up, "counter");
                for (int i=0; i<2*pairs-1; i++)
                {
                    double min = i%2==0 ? 40 : 31;
                    Assert(Keyboard.Times[i+1]-Keyboard.Times[i] >= min, "too short");
                }
            });
        }
        static int Main()
        {
            Check("no game, cancel waiting", t =>
            {
                Game.Running=false;
                t.Start();
                Until(() => Game.Checks>0, "first check");
                Assert(t.Enabled && t.State == TapStatus.Waiting, "waiting state");
                Stopwatch timer = Stopwatch.StartNew();
                t.Pause();
                Assert(timer.ElapsedMilliseconds < 250 && !t.Enabled && Keyboard.Attempts==0, "waiting pause");
            });
            Check("game starts, closes mid-press, stays stopped after reopening", t =>
            {
                Game.Running=false;
                t.Start();
                Until(() => Game.Checks>0, "initial check");
                Thread.Sleep(80);
                Assert(Keyboard.Attempts==0, "unexpected input");
                Game.Running=true;
                Until(() => Keyboard.Down==1, "game open");
                Assert(t.State==TapStatus.Running, "running");
                Game.Running=false;
                Until(() => t.State==TapStatus.GameClosed, "game close");
                Game.Running=true;
                Thread.Sleep(270);
                Assert(!t.Enabled && Keyboard.Up==1 && t.Total==1, "did not remain stopped");
            });
            Check("F15 to F24 and pause mid-press", t =>
            {
                t.Start();
                Until(() => Keyboard.Down==1, "F15");
                t.Key=24;
                Until(() => Keyboard.Down==2, "F24");
                t.Pause();
                Assert(t.State==TapStatus.Paused && t.Total==2 && !t.Enabled, "pause");
                Assert(String.Join(",",Keyboard.Events)=="15,-15,24,-24", "unpaired switch");
                Thread.Sleep(260);
                Assert(Keyboard.Attempts==4, "activity after pause");
                t.Start();
                Until(() => t.Total>=3, "resume");
                t.Pause();
                Assert(t.Total==Keyboard.Up, "resume count");
            });
            Check("busy modifier suppresses taps and recovers", t =>
            {
                Keyboard.Modified=true;
                t.Rate=10;
                t.Start();
                Until(() => Keyboard.BusyChecks>=5, "busy");
                Assert(Keyboard.Attempts==0, "sent while busy");
                Keyboard.Modified=false;
                Until(() => Keyboard.Down==1, "resumed");
                Keyboard.Modified=true;
                Until(() => Keyboard.BusyChecks>=9, "busy again");
                t.Pause();
                Assert(t.Total==1 && Keyboard.Up==1, "release under modifier");
            });
            Cadence(1,3);
            Cadence(5,7);
            Cadence(10,30);
            Check("live change from 5 to 10 and back to 1 /s", t =>
            {
                t.Start();
                Until(() => Keyboard.Down==2, "first interval");
                t.Rate=10;
                Until(() => Keyboard.Down==6, "fast intervals");
                t.Rate=1;
                Until(() => t.Total>=8, "slow intervals");
                t.Pause();
                var ts = Keyboard.Times;
                Console.WriteLine("      periods {0:F1}, {1:F1}, {2:F1} ms",ts[2]-ts[0],(ts[10]-ts[4])/3,ts[14]-ts[12]);
                Assert(Math.Abs(ts[2]-ts[0]-200)<35,"initial rate");
                Assert(Math.Abs((ts[10]-ts[4])/3-100)<25,"fast rate");
                Assert(Math.Abs(ts[14]-ts[12]-1000)<45,"slow rate");
            });
            Check("down rejected, recover on start", t =>
            {
                Keyboard.DenyDown=true;
                t.Start();
                Until(() => t.State==TapStatus.Blocked, "blocked");
                Assert(!t.Enabled && t.Total==0 && Keyboard.Attempts==1, "bad rejection");
                Keyboard.DenyDown=false;
                t.Start();
                Until(() => t.Total==1, "recovery");
            });
            Check("transient release failure", t =>
            {
                Keyboard.DenyUp=2;
                t.Start();
                Until(() => t.Total==1, "release retry");
                t.Pause();
                Assert(Keyboard.Attempts==4 && t.Total==1, "retry count");
            });
            Check("persistent release failure, block tap until recovered", t =>
            {
                Keyboard.DenyUp=100;
                t.Start();
                Until(() => t.State==TapStatus.ReleaseFailed, "release failure");
                t.Start();
                Assert(!t.Enabled && t.State==TapStatus.ReleaseFailed && Keyboard.Down==1 && t.Total==0, "released too soon");
                Keyboard.DenyUp=0;
                t.Key=13;
                t.Start();
                Until(() => t.Total==1, "recovered");
                t.Pause();
                Assert(String.Join(",",Keyboard.Events)=="15,-15,13,-13", "recovery key");
            });
            Check("unexpected game error", t =>
            {
                Game.Error=true;
                t.Start();
                Until(() => t.State==TapStatus.Failed, "worker error");
                Assert(!t.Enabled && Keyboard.Attempts==0,"exception handling");
            });
            Check("rapid stop/restart and dispose", t =>
            {
                for (int n=1;n<=12;n++)
                {
                    t.Start();
                    Until(() => Keyboard.Down==n, "restart");
                    if (n<12) t.Pause();
                }
            });
            Console.WriteLine("Failures: " + failed);
            return failed;
        }
    }
