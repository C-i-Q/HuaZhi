using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HuaZhi
{
    sealed class Hotkeys : NativeWindow, IDisposable
    {
        static readonly string Caption = System.Reflection.Assembly.GetEntryAssembly().GetName().Name + ".Hotkey.323B0785-203C-4C33-90DF-54160C1EF09B";
        const int Open = 0x8000 + 42;
        int currentId;
        public string Active { get; private set; }
        public event Action Triggered;
        public event Action OpenRequested;

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, int modifiers, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string name, string caption);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        public Hotkeys() { CreateHandle(new CreateParams { Caption = Caption }); }

        public static void OpenExisting()
        {
            IntPtr other = FindWindow(null, Caption);
            if (other != IntPtr.Zero) PostMessage(other, Open, IntPtr.Zero, IntPtr.Zero);
        }

        public void Apply(string shortcut, Action persist)
        {
            var parsed = Shortcut.Parse(shortcut);
            if (Active == parsed.ToString()) { persist(); return; }
            // Hold the original binding until both the new registration and the disk write succeed.
            int nextId = currentId == 1 ? 2 : 1;
            if (!RegisterHotKey(Handle, nextId, parsed.Modifiers | 0x4000, parsed.Key))
                throw new InvalidOperationException("快捷键已被占用，请展开设置更换组合键。");
            try { persist(); }
            catch { UnregisterHotKey(Handle, nextId); throw; }
            if (currentId != 0) UnregisterHotKey(Handle, currentId);
            currentId = nextId;
            Active = parsed.ToString();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && currentId != 0 && m.WParam.ToInt32() == currentId)
            {
                if (Triggered != null) Triggered();
            }
            else if (m.Msg == Open) { if (OpenRequested != null) OpenRequested(); }
            else base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (currentId != 0) UnregisterHotKey(Handle, currentId);
            currentId = 0;
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
