using System;

namespace PawTap
{
    internal sealed class Shortcut
    {
        const uint NoRepeat = 0x4000, CtrlAlt = 3;

        readonly int id, fallback;
        bool registered, wasDown;
        int polledKey;
        public string Name { get; private set; }
        public bool Available { get { return Name != null; } }
        public bool NeedsPolling { get { return polledKey != 0; } }

        public Shortcut(int id, int fallback)
        {
            this.id = id;
            this.fallback = fallback;
        }

        public void Bind(IntPtr hwnd, int code, int simulated)
        {
            TapKey key = TapKey.Find(code);
            if (key.Vk != TapKey.Find(simulated).Vk)
            {
                // F12 is reserved for the debugger. Modifier keys also cannot be
                // registered reliably on their own. Check only the chosen key.
                if (key.Vk == TapKey.F12 || key.IsModifier)
                {
                    polledKey = key.Vk;
                    wasDown = NativeInput.Down(polledKey);
                    Name = key.Name;
                    return;
                }
                if (NativeInput.RegisterHotKey(hwnd, id, NoRepeat, (uint)key.Vk))
                {
                    registered = true;
                    Name = key.Name;
                    return;
                }
            }
            // A simulated press must never toggle either action.
            registered = NativeInput.RegisterHotKey(hwnd, id, NoRepeat | CtrlAlt, (uint)fallback);
            Name = registered ? "Ctrl+Alt+" + TapKey.Find(fallback).Name : null;
        }

        public bool Pressed()
        {
            if (!NeedsPolling) return false;
            bool down = NativeInput.Down(polledKey);
            bool pressed = down && !wasDown;
            wasDown = down;
            return pressed;
        }

        public bool Matches(IntPtr messageId)
        {
            return registered && messageId.ToInt32() == id;
        }

        public void Unbind(IntPtr hwnd)
        {
            if (registered) NativeInput.UnregisterHotKey(hwnd, id);
            registered = false;
            polledKey = 0;
            Name = null;
        }
    }
}
