using System;
using System.IO;

namespace PawTap
{
    internal sealed class Settings
    {
        public int Key = TapKey.F15, Rate = 5;
        public int KeyboardHotkey = TapKey.F8, MouseHotkey = TapKey.F9;
        public static readonly int[] Intervals = { 100, 200, 500, 1000, 2000, 3000, 5000,
            10000, 15000, 30000, 60000, 120000, 300000, 600000 };
        public int MouseIntervalMs = 2000;
        public bool AutoStart = true;
        readonly string file;

        public Settings(string path = null)
        {
            file = path ?? Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "PawTap", "options.ini");
        }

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
                    // Version 1.2 stored the function-key number, not a virtual key.
                    if (parts[0] == "Key" && int.TryParse(parts[1], out n) && n >= 1 && n <= 24)
                        Key = TapKey.F1 + n - 1;
                    if (int.TryParse(parts[1], out n) && TapKey.Find(n) != null)
                    {
                        if (parts[0] == "KeyCode") Key = n;
                        if (parts[0] == "KeyboardHotkey") KeyboardHotkey = TapKey.Find(n).Vk;
                        if (parts[0] == "MouseHotkey") MouseHotkey = TapKey.Find(n).Vk;
                    }
                    if (parts[0] == "Rate" && int.TryParse(parts[1], out n) && n >= 1 && n <= 10) Rate = n;
                    if (parts[0] == "AutoStart" && bool.TryParse(parts[1], out b)) AutoStart = b;
                    if (parts[0] == "MouseIntervalMs" && int.TryParse(parts[1], out n)
                        && Array.IndexOf(Intervals, n) >= 0) MouseIntervalMs = n;
                }
                if (KeyboardHotkey == MouseHotkey)
                {
                    KeyboardHotkey = TapKey.F8;
                    MouseHotkey = TapKey.F9;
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
                    TapKey.Find(Key).IsFunction ? "Key=" + (Key - TapKey.F1 + 1) : "KeyCode=" + Key,
                    "Rate=" + Rate, "AutoStart=" + AutoStart, "MouseIntervalMs=" + MouseIntervalMs,
                    "KeyboardHotkey=" + KeyboardHotkey, "MouseHotkey=" + MouseHotkey
                });
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
