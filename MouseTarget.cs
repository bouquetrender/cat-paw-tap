using System.Runtime.InteropServices;

namespace PawTap
{
    // Click at the current pointer. No game, window, focus or hit-test requirement.
    internal sealed class MouseTarget : IMouseTarget
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Point { public int x, y; }

        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

        public bool Position(out int x, out int y)
        {
            Point here;
            bool ok = GetCursorPos(out here);
            x = here.x;
            y = here.y;
            return ok;
        }

        public bool Busy()
        {
            return NativeInput.ModifierDown() || NativeInput.Down(1) || NativeInput.Down(2) ||
                NativeInput.Down(4) || NativeInput.Down(5) || NativeInput.Down(6);
        }

        bool swapped;
        public bool Send(bool up)
        {
            if (!up) swapped = GetSystemMetrics(23) != 0; // SM_SWAPBUTTON
            return NativeInput.SendPrimary(up, swapped);
        }

        public void Dispose() { }
    }
}
