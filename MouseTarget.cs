using System;
using System.Runtime.InteropServices;

namespace PawTap
{
    // Hit testing is deliberately conservative. An empty spot on a click-through
    // overlay may belong to a completely unrelated application underneath it.
    internal sealed class MouseTarget : IMouseTarget
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Point { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        struct GuiThreadInfo
        {
            public uint size, flags;
            public IntPtr active, focus, capture, menuOwner, moveSize, caret;
            public int left, top, right, bottom;
        }

        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

        readonly Game game = new Game();
        public bool GameOpen() { return game.IsOpen(); }

        public bool Position(out int x, out int y)
        {
            Point here;
            bool ok = GetCursorPos(out here);
            x = here.x;
            y = here.y;
            return ok;
        }

        public bool CanClick(int x, int y)
        {
            if (NativeInput.ModifierDown() || NativeInput.Down(1) || NativeInput.Down(2) ||
                NativeInput.Down(4) || NativeInput.Down(5) || NativeInput.Down(6)) return false;
            GuiThreadInfo gui = new GuiThreadInfo();
            gui.size = (uint)Marshal.SizeOf(typeof(GuiThreadInfo));
            if (!GetGUIThreadInfo(0, ref gui) || gui.capture != IntPtr.Zero ||
                gui.menuOwner != IntPtr.Zero || gui.moveSize != IntPtr.Zero) return false;
            IntPtr hit = WindowFromPoint(new Point { x = x, y = y });
            uint owner;
            if (hit == IntPtr.Zero || GetWindowThreadProcessId(hit, out owner) == 0 ||
                owner != game.ProcessId || !IsWindowEnabled(hit) || !IsWindowVisible(hit)) return false;
            if ((GetWindowLong(hit, -20) & 0x20) != 0) return false; // WS_EX_TRANSPARENT
            Point here;
            return GetCursorPos(out here) && here.x == x && here.y == y && WindowFromPoint(here) == hit;
        }

        bool right;
        public bool Send(bool up)
        {
            if (!up) right = GetSystemMetrics(23) != 0; // SM_SWAPBUTTON
            return NativeInput.SendPrimary(up, right);
        }

        public void Dispose() { game.Dispose(); }
    }
}
