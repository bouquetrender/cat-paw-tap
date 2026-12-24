using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace PawTap
{
    internal static class NativeInput
    {
        public static int Held;
        public static uint Key, Modifiers;
        public static bool Occupied;
        public static bool Down(int key) { return Held == key; }
        public static bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key)
        {
            Key = key;
            Modifiers = modifiers;
            return !Occupied || (modifiers & 3) == 3;
        }
        public static bool UnregisterHotKey(IntPtr hwnd, int id)
        {
            Key = Modifiers = 0;
            return true;
        }
    }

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
                if (TapKey.Find(key) == null) Problem = "unexpected key";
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
            Check("keyboard layout, legacy settings and all key round-trips", t =>
            {
                string path = Path.GetTempFileName();
                try
                {
                    File.WriteAllLines(path, new[] { "Key=14", "Rate=10", "AutoStart=True", "MouseIntervalMs=1000" });
                    var prefs = new Settings(path);
                    prefs.Read();
                    Assert(prefs.Key == 0x7D && prefs.Rate == 10 && prefs.AutoStart && prefs.MouseIntervalMs == 1000, "legacy settings");
                    Assert(prefs.KeyboardHotkey == TapKey.F8 && prefs.MouseHotkey == TapKey.F9, "default shortcuts");
                    for (int n = 1; n <= 24; n++) Assert(TapKey.Find(0x6F + n).Name == "F" + n, "function key");
                    foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") Assert(TapKey.Find(c).Vk == c, "letter or number");
                    Assert(TapKey.Find(TapKey.NumEnter).Vk == 13 && TapKey.Find(TapKey.NumEnter).Extended &&
                        !TapKey.Find(13).Extended && TapKey.Find(0x27).Extended && !TapKey.Find(0xA1).Extended, "extended keys");
                    int count = 0;
                    foreach (TapKey key in TapKey.All)
                    {
                        prefs.Key = key.Code;
                        prefs.KeyboardHotkey = key.Vk;
                        prefs.MouseHotkey = key.Vk == TapKey.F1 ? TapKey.F9 : TapKey.F1;
                        Assert(prefs.Save(), "save");
                        var copy = new Settings(path);
                        copy.Read();
                        Assert(copy.Key == key.Code && copy.KeyboardHotkey == key.Vk && copy.MouseHotkey == prefs.MouseHotkey, key.Name);
                        count++;
                    }
                    Console.WriteLine("      checked {0} key choices", count);
                    File.WriteAllLines(path, new[] { "KeyCode=1", "KeyboardHotkey=65", "MouseHotkey=65" });
                    var invalid = new Settings(path);
                    invalid.Read();
                    Assert(invalid.Key == TapKey.F15 && invalid.KeyboardHotkey == TapKey.F8 &&
                        invalid.MouseHotkey == TapKey.F9, "invalid and duplicate assignments");
                }
                finally { File.Delete(path); }
            });
            Check("shortcut conflicts, F12 and modifier key repeat suppression", t =>
            {
                var hotkey = new Shortcut(876, TapKey.F8);
                var mouse = new Shortcut(877, TapKey.F9);
                IntPtr hwnd = IntPtr.Zero;
                hotkey.Bind(hwnd, TapKey.F1, TapKey.F15);
                Assert(hotkey.Name == "F1" && NativeInput.Key == TapKey.F1 && NativeInput.Modifiers == 0x4000, "F1");
                hotkey.Unbind(hwnd);
                hotkey.Bind(hwnd, TapKey.F8, TapKey.F8);
                Assert(hotkey.Name == "Ctrl+Alt+F8" && NativeInput.Modifiers == 0x4003, "F8 conflict");
                hotkey.Unbind(hwnd);
                mouse.Bind(hwnd, TapKey.F9, TapKey.F9);
                Assert(mouse.Name == "Ctrl+Alt+F9" && NativeInput.Modifiers == 0x4003, "F9 conflict");
                mouse.Unbind(hwnd);
                hotkey.Bind(hwnd, 13, TapKey.NumEnter);
                Assert(NativeInput.Key != 13, "keypad Enter conflict");
                hotkey.Unbind(hwnd);
                NativeInput.Occupied = true;
                hotkey.Bind(hwnd, 'A', 'B');
                Assert(hotkey.Name == "Ctrl+Alt+F8", "occupied key");
                hotkey.Unbind(hwnd);
                NativeInput.Occupied = false;
                foreach (int code in new[] { TapKey.F12, 0xA3, 0x5B })
                {
                    hotkey.Bind(hwnd, code, TapKey.F15);
                    Assert(hotkey.NeedsPolling && !hotkey.Pressed() && NativeInput.Key == 0, "poll selected key only");
                    NativeInput.Held = code;
                    Assert(hotkey.Pressed() && !hotkey.Pressed(), "repeated press");
                    NativeInput.Held = 0;
                    Assert(!hotkey.Pressed(), "release");
                    hotkey.Unbind(hwnd);
                    Assert(!hotkey.Available && !hotkey.NeedsPolling, "unbind");
                }
            });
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
                t.Key=TapKey.F24;
                Until(() => Keyboard.Down==2, "F24");
                t.Pause();
                Assert(t.State==TapStatus.Paused && t.Total==2 && !t.Enabled, "pause");
                Assert(String.Join(",",Keyboard.Events)=="126,-126,135,-135", "unpaired switch");
                Thread.Sleep(260);
                Assert(Keyboard.Attempts==4, "activity after pause");
                t.Start();
                Until(() => t.Total>=3, "resume");
                t.Pause();
                Assert(t.Total==Keyboard.Up, "resume count");
            });
            Check("editing holds input, switching among new keys releases the previous one", t =>
            {
                t.Rate = 10;
                t.Editing = true;
                t.Start();
                Until(() => t.State == TapStatus.Running, "start editing");
                Thread.Sleep(150);
                Assert(Keyboard.Attempts == 0, "input during key selection");
                int[] keys = { TapKey.F1, TapKey.F8, TapKey.F9, TapKey.F12, 'A', '0', 0x20, 0x27, 0xBA, 0xA3, TapKey.NumEnter };
                t.Key = keys[0];
                t.Editing = false;
                for (int i = 0; i < keys.Length; i++)
                {
                    Until(() => Keyboard.Down >= i+1, "new key press");
                    Assert(Keyboard.Events[i*2] == keys[i], "wrong key");
                    if (i+1 < keys.Length) t.Key = keys[i+1];
                }
                t.Pause();
                Assert(Keyboard.Up == keys.Length, "release after last key");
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
                t.Key=TapKey.F1 + 12;
                t.Start();
                Until(() => t.Total==1, "recovered");
                t.Pause();
                Assert(String.Join(",",Keyboard.Events)=="126,-126,124,-124", "recovery key");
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
