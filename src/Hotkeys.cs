using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VRCSoundboard
{
    // Plain RegisterHotKey: no keyboard hook, so nothing for an anti-cheat to object to.
    class HotkeyWindow : NativeWindow
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr h, int id, int mod, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        static bool Pressed(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
        // Whether the whole combination is held right now. Windows only announces the press, so the release is checked for.
        public static bool Down(int keys)
        {
            var k = (Keys)keys;
            return Pressed((int)(k & Keys.KeyCode)) && ((k & Keys.Alt) == 0 || Pressed(0x12)) && ((k & Keys.Control) == 0 || Pressed(0x11)) && ((k & Keys.Shift) == 0 || Pressed(0x10));
        }
        readonly Dictionary<int, Action> actions = new Dictionary<int, Action>();
        int next = 1;
        public HotkeyWindow() { CreateHandle(new CreateParams { Caption = "VRCSoundboardHotkeys" }); }

        public void Clear() { foreach (int id in actions.Keys) UnregisterHotKey(Handle, id); actions.Clear(); }

        public bool Add(int keys, Action a)
        {
            var k = (Keys)keys; int mod = 0x4000;                 // no auto-repeat
            if ((k & Keys.Alt) != 0) mod |= 1;
            if ((k & Keys.Control) != 0) mod |= 2;
            if ((k & Keys.Shift) != 0) mod |= 4;
            int id = next++;
            if (!RegisterHotKey(Handle, id, mod, (int)(k & Keys.KeyCode))) return false;
            actions[id] = a; return true;
        }

        protected override void WndProc(ref Message m)
        {
            Action a;
            if (m.Msg == 0x0312 && actions.TryGetValue((int)m.WParam, out a)) a();
            base.WndProc(ref m);
        }
    }

    class HotkeyBox : TextBox
    {
        int keys;
        public event EventHandler HotkeyChanged;
        public HotkeyBox() { ReadOnly = true; BackColor = System.Drawing.SystemColors.Window; ShortcutsEnabled = false; Show2(); }
        public int Hotkey { get { return keys; } set { keys = value; Show2(); } }
        void Show2() { Text = keys == 0 ? "None" : Describe(keys); }

        [DllImport("user32.dll")] static extern int MapVirtualKey(int code, int type);
        public static string Describe(int keys)
        {
            if (keys == 0) return "";
            var k = (Keys)keys; var c = k & Keys.KeyCode; string s = "";
            if ((k & Keys.Control) != 0) s += "Ctrl+";
            if ((k & Keys.Alt) != 0) s += "Alt+";
            if ((k & Keys.Shift) != 0) s += "Shift+";
            if (c >= Keys.D0 && c <= Keys.D9) return s + (char)c;
            if (c >= Keys.NumPad0 && c <= Keys.NumPad9) return s + "Num " + (c - Keys.NumPad0);
            if (c.ToString().StartsWith("Oem")) { int ch = MapVirtualKey((int)c, 2) & 0xFFFF; if (ch > 32) return s + (char)ch; }
            return s + c;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            var c = k & Keys.KeyCode;
            if (c == Keys.ShiftKey || c == Keys.ControlKey || c == Keys.Menu) return true;
            if (c == Keys.Tab || k == Keys.Escape || k == Keys.Enter || k == (Keys.Alt | Keys.F4)) return base.ProcessCmdKey(ref msg, k);
            Hotkey = (k == Keys.Back || k == Keys.Delete) ? 0 : (int)k;
            if (HotkeyChanged != null) HotkeyChanged(this, EventArgs.Empty);
            return true;
        }
    }
}
