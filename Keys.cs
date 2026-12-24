using System;
using System.Collections.Generic;

namespace PawTap
{
    // Codes are Windows virtual keys, with one extra bit to distinguish keypad Enter.
    internal sealed class TapKey
    {
        public const int F1 = 0x70, F8 = 0x77, F9 = 0x78, F12 = 0x7B, F15 = 0x7E, F24 = 0x87;
        public const int NumEnter = 0x10D;
        public readonly int Code, Vk;
        public readonly string Name, Group;
        public readonly bool Extended;
        public bool IsModifier { get { return (Vk >= 0xA0 && Vk <= 0xA5) || Vk == 0x5B || Vk == 0x5C; } }
        public bool IsFunction { get { return Vk >= F1 && Vk <= F24; } }
        static readonly Dictionary<int, TapKey> byCode = new Dictionary<int, TapKey>();
        static readonly List<TapKey> keys = new List<TapKey>();
        public static IEnumerable<TapKey> All { get { return keys; } }

        TapKey(string group, int code, string name, bool extended)
        {
            Group = group;
            Code = code;
            Vk = code & 0xFF;
            Name = name;
            Extended = extended;
        }

        public static TapKey Find(int code)
        {
            TapKey key;
            return byCode.TryGetValue(code, out key) ? key : null;
        }

        static void Add(string group, int code, string name, bool extended = false)
        {
            TapKey key = new TapKey(group, code, name, extended);
            byCode.Add(code, key);
            keys.Add(key);
        }

        static TapKey()
        {
            for (int n = 1; n <= 24; n++) Add("功能键", F1 + n - 1, "F" + n);
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") Add("字母和数字", c, c.ToString());
            const string symbols = "符号";
            Add(symbols, 0xC0, "` ~");
            Add(symbols, 0xBD, "- _");
            Add(symbols, 0xBB, "= +");
            Add(symbols, 0xDB, "[ {");
            Add(symbols, 0xDD, "] }");
            Add(symbols, 0xDC, "\\ |");
            Add(symbols, 0xBA, "; :");
            Add(symbols, 0xDE, "' \"");
            Add(symbols, 0xBC, ", <");
            Add(symbols, 0xBE, ". >");
            Add(symbols, 0xBF, "/ ?");
            Add(symbols, 0xE2, "ISO \\");

            const string edit = "编辑和导航";
            Add(edit, 0x1B, "Esc");
            Add(edit, 0x09, "Tab");
            Add(edit, 0x20, "空格");
            Add(edit, 0x0D, "Enter");
            Add(edit, 0x08, "退格");
            Add(edit, 0x2D, "Insert", true);
            Add(edit, 0x2E, "Delete", true);
            Add(edit, 0x24, "Home", true);
            Add(edit, 0x23, "End", true);
            Add(edit, 0x21, "PgUp", true);
            Add(edit, 0x22, "PgDn", true);
            Add(edit, 0x25, "←", true);
            Add(edit, 0x26, "↑", true);
            Add(edit, 0x28, "↓", true);
            Add(edit, 0x27, "→", true);

            const string system = "修饰键和系统键";
            Add(system, 0xA0, "左 Shift");
            Add(system, 0xA1, "右 Shift");
            Add(system, 0xA2, "左 Ctrl");
            Add(system, 0xA3, "右 Ctrl", true);
            Add(system, 0xA4, "左 Alt");
            Add(system, 0xA5, "右 Alt", true);
            Add(system, 0x5B, "左 Win", true);
            Add(system, 0x5C, "右 Win", true);
            Add(system, 0x5D, "菜单", true);
            Add(system, 0x14, "Caps Lock");
            Add(system, 0x91, "Scroll Lock");
            Add(system, 0x2C, "PrtSc", true);
            Add(system, 0x13, "Pause");

            const string pad = "数字小键盘";
            for (int n = 0; n <= 9; n++) Add(pad, 0x60 + n, "Num " + n);
            Add(pad, 0x6E, "Num .");
            Add(pad, 0x6B, "Num +");
            Add(pad, 0x6D, "Num -");
            Add(pad, 0x6A, "Num *");
            Add(pad, 0x6F, "Num /", true);
            Add(pad, NumEnter, "Num Enter", true);
            Add(pad, 0x90, "Num Lock");
            Add(pad, 0x0C, "Clear");
            Add(pad, 0x6C, "分隔符");

            string[] media = { "浏览器后退", "浏览器前进", "刷新", "停止加载", "搜索", "收藏夹", "主页",
                "静音", "音量 −", "音量 +", "下一曲", "上一曲", "停止播放", "播放/暂停", "邮件",
                "媒体选择", "应用 1", "应用 2" };
            for (int i = 0; i < media.Length; i++) Add("多媒体和浏览器", 0xA6 + i, media[i], true);

            const string ime = "输入法和其他键盘布局";
            Add(ime, 0x15, "假名/韩文");
            Add(ime, 0x19, "汉字");
            Add(ime, 0x1C, "转换");
            Add(ime, 0x1D, "无转换");
            Add(ime, 0x1E, "接受");
            Add(ime, 0x1F, "模式切换");
            Add(ime, 0x16, "IME 开");
            Add(ime, 0x1A, "IME 关");
            Add(ime, 0xDF, "OEM 8");
        }
    }
}
