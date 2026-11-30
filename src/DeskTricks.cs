// GlassDesk 2.2 - two desktop tricks:
//  • Double-click an empty spot on the desktop: every fence, widget and desktop icon hides, for a
//    clean wallpaper (screenshots, video calls). Double-click again and they come back.
//  • Peek (Ctrl + Alt + Space): your fences and widgets come up on top of your open apps for a moment.
//    Pick a file, press Esc or click outside them, and they go back behind your windows.
// GlassDesk does not hook the mouse or change Explorer: it only checks, a few times a second, whether the
// left button went down over the desktop itself, and asks the desktop whether an icon is selected.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace GlassDesk
{
    internal sealed class DesktopDoubleClick : IDisposable
    {
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

        readonly App app;
        readonly Timer timer;
        bool wasDown, doubleClickEnabled;
        int lastDownAt; Point lastDownPt;

        public DesktopDoubleClick(App app)
        {
            this.app = app;
            timer = new Timer { Interval = 15 };
            timer.Tick += delegate { Check(); };
        }
        public bool Enabled
        {
            get { return doubleClickEnabled; }
            set { doubleClickEnabled = value; UpdateMonitoring(); }
        }

        internal void UpdateMonitoring()
        {
            bool shouldRun = Native.IsWindows && (doubleClickEnabled || app.SelectedLooseIcon != null);
            if (shouldRun == timer.Enabled) return;
            if (shouldRun)
            {
                wasDown = PrimaryButtonDown();
                timer.Start();
            }
            else
            {
                lastDownAt = 0;
                timer.Stop();
            }
        }

        public void Dispose() { timer.Dispose(); }

        static string Cls(IntPtr h) { var sb = new StringBuilder(64); GetClassName(h, sb, sb.Capacity); return sb.ToString(); }

        /// <summary>True when the point is on the Windows desktop itself (not on an app, the taskbar or a GlassDesk panel).</summary>
        internal static bool OnDesktop(Point p)
        {
            return IsDesktopWindow(WindowAt(p));
        }

        static IntPtr WindowAt(Point p) { return WindowFromPoint(new POINT { x = p.X, y = p.Y }); }

        static bool IsDesktopWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            string c = Cls(h);
            if (c == "SysListView32") { IntPtr par = GetParent(h); if (par == IntPtr.Zero || Cls(par) != "SHELLDLL_DefView") return false; }
            else if (c != "SHELLDLL_DefView" && c != "WorkerW" && c != "Progman") return false;
            string root = Cls(GetAncestor(h, 2 /* GA_ROOT */));
            return root == "Progman" || root == "WorkerW";
        }

        static bool PrimaryButtonDown()
        {
            int vk = GetSystemMetrics(23 /* SM_SWAPBUTTON */) != 0 ? 2 : 1;
            return Native.GetAsyncKeyState(vk) < 0;
        }

        void Check()
        {
            bool down = PrimaryButtonDown();
            if (down == wasDown) return;
            wasDown = down;
            if (!down) return;
            Point p = Cursor.Position;
            IntPtr target = WindowAt(p);
            var selected = app.SelectedLooseIcon;
            if (selected != null && (!selected.IsHandleCreated || target != selected.Handle)) app.SelectLooseIcon(null);
            if (!doubleClickEnabled || !IsDesktopWindow(target)) { lastDownAt = 0; return; }
            int now = Environment.TickCount;
            int dx = GetSystemMetrics(36 /* SM_CXDOUBLECLK */), dy = GetSystemMetrics(37);
            if (lastDownAt != 0 && unchecked(now - lastDownAt) <= GetDoubleClickTime() && Math.Abs(p.X - lastDownPt.X) <= dx && Math.Abs(p.Y - lastDownPt.Y) <= dy)
            {
                lastDownAt = 0;
                if (!Native.DesktopIconSelected()) app.ToggleClean();
            }
            else { lastDownAt = now; lastDownPt = p; }
        }
    }

    /// <summary>The dark see-through layer behind the panels while peeking. Clicking it ends the peek.</summary>
    internal sealed class PeekShade : Form
    {
        readonly Timer fade;
        public PeekShade(Action done)
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black; Opacity = 0; TopMost = true; KeyPreview = true;
            Bounds = SystemInformation.VirtualScreen;
            Text = App.ProductName + " peek";
            MouseDown += delegate { done(); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) done(); };
            fade = new Timer { Interval = 15 };
            int start = Environment.TickCount;
            fade.Tick += delegate { double t = Math.Min(1, (Environment.TickCount - start) / 160.0); Opacity = 0.45 * t; if (t >= 1) fade.Stop(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnShown(EventArgs e) { base.OnShown(e); fade.Start(); }
        protected override void Dispose(bool disposing) { if (disposing) fade.Dispose(); base.Dispose(disposing); }
    }
}
