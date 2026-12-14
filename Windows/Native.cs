using System;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FrameGauge
{
    class Target
    {
        public int Pid;
        public IntPtr Handle;
        public string Name, Title;
        public override string ToString()
        {
            if (Pid == 0) return "自動跟隨前景程式";
            return Name+"   ·   "+Title;
        }
    }

    static class Native
    {
        delegate bool EnumCallback(IntPtr hwnd, IntPtr data);
        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect { public int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { public int cb; public Rect Monitor, Work; public int flags; }
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumCallback fn, IntPtr data);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int id);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder buffer, int size);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int id);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int id, int value);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, int k);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int key, ref int value, int bytes);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int key, out int value, int bytes);
        public static readonly int Self = Process.GetCurrentProcess().Id;

        public static int Pid(IntPtr hwnd)
        {
            int id;
            return GetWindowThreadProcessId(hwnd, out id) == 0 ? 0 : id;
        }

        public static bool Exists(Target t)
        {
            return t!=null && t.Pid!=0 && Pid(t.Handle)==t.Pid;
        }

        public static Target Describe(IntPtr hwnd)
        {
            int id = Pid(hwnd), cloaked;
            if (id==0 || id==Self || !IsWindowVisible(hwnd) || (GetWindowLong(hwnd,-20)&0x80)!=0) return null;
            if (DwmGetWindowAttribute(hwnd,14,out cloaked,4)==0 && cloaked!=0) return null;
            var title = new StringBuilder(256);
            GetWindowText(hwnd, title, title.Capacity);
            string name;
            try { using (var p = Process.GetProcessById(id)) name=p.ProcessName; }
            catch (Exception) { name = "PID "+id; }
            switch (name.ToLowerInvariant())
            {
                case "explorer": case "shellexperiencehost": case "searchhost": case "startmenuexperiencehost":
                case "textinputhost": case "lockapp": case "dwm": case "framegauge": return null;
            }
            Rect bounds;
            if (!GetWindowRect(hwnd,out bounds) || bounds.Right-bounds.Left<120 || bounds.Bottom-bounds.Top<80) return null;
            return new Target { Pid=id, Handle=hwnd, Name=name, Title=title.Length>0?title.ToString().Trim():"#"+id };
        }

        public static List<Target> Choices()
        {
            var result = new List<Target> { new Target() };
            EnumWindows(delegate(IntPtr hwnd,IntPtr data) {
                var t=Describe(hwnd);
                if (t!=null) result.Add(t);
                return true;
            }, IntPtr.Zero);
            return result;
        }

        public static void DarkCaption(IntPtr hwnd)
        {
            int on=1;
            if (DwmSetWindowAttribute(hwnd,20,ref on,4)!=0) DwmSetWindowAttribute(hwnd,19,ref on,4);
        }

        public const int HudFlags = 0x08000000 | 0x80 | 0x20; // NOACTIVATE | TOOLWINDOW | TRANSPARENT
        public static void MakeHud(IntPtr hwnd)
        {
            SetWindowLong(hwnd, -20, GetWindowLong(hwnd,-20) | HudFlags);
        }

        public static Point Corner(IntPtr hud, IntPtr game)
        {
            var info = new MonitorInfo { cb = Marshal.SizeOf(typeof(MonitorInfo)) };
            GetMonitorInfo(MonitorFromWindow(game, game==IntPtr.Zero?1:2), ref info);
            int offset = (int)Math.Round(12*Math.Max(96u, GetDpiForWindow(hud))/96.0);
            return new Point(info.Monitor.Left+offset, info.Monitor.Top+offset);
        }

        public static void Place(IntPtr hud, IntPtr game)
        {
            Point p=Corner(hud,game);
            // Preserve keyboard focus. Reassert topmost when games recreate a swap chain or activate a full-screen window.
            SetWindowPos(hud, new IntPtr(-1), (int)p.X, (int)p.Y, 0,0, 0x0001 | 0x0010 | 0x0200);
        }
    }
}
