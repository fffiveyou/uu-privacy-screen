using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace UUPrivacy
{
    internal sealed class PrivacyScreen : Form
    {
        [DllImport("user32", SetLastError = true)]
        static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32", SetLastError = true)]
        static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);
        [DllImport("user32", SetLastError = true)]
        static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        [DllImport("user32", CharSet = CharSet.Unicode)]
        static extern bool SystemParametersInfo(uint action, uint length, StringBuilder path, uint flags);

        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")]
        static extern IntPtr GetStyle(IntPtr w, int index);
        [DllImport("user32", EntryPoint = "SetWindowLongPtrW")]
        static extern IntPtr SetStyle(IntPtr w, int index, IntPtr style);
        readonly Image wallpaper;
        Image signInBackdrop;
        readonly Action askPassword;
        readonly bool corner;
        bool passThrough, disposingCover, hovered, keyboardEnabled;
        Keys pendingWake;
        internal void EnableKeyboardWake(bool enable)
        {
            if (keyboardEnabled == enable) return;
            keyboardEnabled = enable;
            pendingWake = Keys.None;
            Invalidate();
        }

        // Only handle the cover's own messages. Never register a global hotkey
        // or consume keys intended for the user's remote desktop.
        internal bool HandleWakeKey(Keys key, bool down, bool repeat)
        {
            if (corner || passThrough || !keyboardEnabled) return false;
            if (key != Keys.Space && key != Keys.Enter)
            {
                pendingWake = Keys.None;
                return false;
            }
            if (down)
            {
                if (!repeat) pendingWake = pendingWake == Keys.None ? key : Keys.None;
            }
            else
            {
                bool wake = pendingWake == key;
                pendingWake = Keys.None;
                if (wake) askPassword();
            }
            return true;
        }
        public override bool PreProcessMessage(ref Message m)
        {
            // Consume the initial press and repeats before TranslateMessage.
            if ((m.Msg == 0x100 || m.Msg == 0x104) &&
                HandleWakeKey((Keys)m.WParam.ToInt32() | ModifierKeys, true,
                              (m.LParam.ToInt64() & 0x40000000) != 0)) return true;
            return base.PreProcessMessage(ref m);
        }
        protected override void WndProc(ref Message m)
        {
            if ((m.Msg == 0x101 || m.Msg == 0x105) &&
                HandleWakeKey((Keys)m.WParam.ToInt32() | ModifierKeys, false, false)) return;
            base.WndProc(ref m);
        }
        protected override void OnDeactivate(EventArgs e)
        {
            pendingWake = Keys.None;
            base.OnDeactivate(e);
        }
        public PrivacyScreen(Rectangle bounds, Image background, Action unlock, bool cornerOnly)
        {
            wallpaper = background;
            askPassword = unlock;
            corner = cornerOnly;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = bounds;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            Text = "防窥屏";
            if (corner)
            {
                BackColor = Color.DarkSlateGray;
                using (var circle = new GraphicsPath())
                {
                    circle.AddEllipse(0, 0, bounds.Width - 1, bounds.Height - 1);
                    Region = new Region(circle);
                }
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x00080000 | 0x00000080;
                if (passThrough) p.ExStyle |= 0x08000000 | 0x00000020;
                return p;
            }
        }
        internal void AllowRemoteInput(bool allow)
        {
            if (passThrough == allow) return;
            pendingWake = Keys.None;
            passThrough = allow;
            if (!IsHandleCreated) return;
            long style = GetStyle(Handle, -20).ToInt64();
            const int mask = 0x08000000 | 0x20;
            SetStyle(Handle, -20, new IntPtr(allow ? style | mask : style & ~(long)mask));
        }
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (corner) { hovered = true; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (corner) { hovered = false; Invalidate(); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (corner && e.Button == MouseButtons.Left) askPassword();
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!disposingCover && e.CloseReason == CloseReason.UserClosing)
            e.Cancel = true;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) disposingCover = true;
            base.Dispose(disposing);
        }
        internal static void Exclude(IntPtr handle)
        {
            uint affinity;
            if (!SetWindowDisplayAffinity(handle, 0x11) ||
                !GetWindowDisplayAffinity(handle, out affinity) || affinity != 0x11)
                throw new InvalidOperationException("Windows 无法把防窥窗口排除在屏幕采集之外。");
        }
        public void Prepare()
        {
            var handle = Handle;
            if (!SetLayeredWindowAttributes(handle, 0, 255, 2))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Exclude(handle);
        }
        public static Image LoadWallpaper()
        {
            try
            {
                var path = new StringBuilder(1024);
                if (!SystemParametersInfo(0x73, (uint)path.Capacity, path, 0)) return null;
                string file = path.ToString();
                if (file.StartsWith(@"\\") || !File.Exists(file)) return null;
                return LoadPicture(file);
            }
            catch (Exception) { return null; }
        }
        internal static Bitmap LoadPicture(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (var source = Image.FromStream(stream, true, true))
                return new Bitmap(source);
        }
        internal Bitmap CreateSignInBackdrop()
        {
            // Downsample the same centered crop as the clock screen before softening it.
            var size = ClientSize;
            float factor = 72f / Math.Max(1, Math.Max(size.Width, size.Height));
            var small = new Bitmap(Math.Max(2, (int)(size.Width * factor)),
                Math.Max(2, (int)(size.Height * factor)));
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                DrawWallpaper(g, new Rectangle(Point.Empty, small.Size), false);
            }
            return small;
        }
        internal void SetSignInBackdrop(Image value)
        {
            signInBackdrop = value;
            Invalidate();
        }
        internal static void PaintSignInBackdrop(Graphics g, Rectangle area, Image small)
        {
            using (var edges = new System.Drawing.Imaging.ImageAttributes())
            {
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(small, area, 0, 0, small.Width, small.Height, GraphicsUnit.Pixel, edges);
            }
            using (var tint = new LinearGradientBrush(area, Color.FromArgb(116, 10, 15, 23),
                Color.FromArgb(154, 8, 13, 20), LinearGradientMode.Vertical))
                g.FillRectangle(tint, area);
        }
        void DrawWallpaper(Graphics g, Rectangle area, bool dim)
        {
            if (wallpaper == null)
            {
                using (var fill = new LinearGradientBrush(area, Color.FromArgb(23, 52, 76),
                    Color.FromArgb(12, 22, 39), 65f)) g.FillRectangle(fill, area);
                return;
            }
            float scale = Math.Max((float)area.Width / wallpaper.Width, (float)area.Height / wallpaper.Height);
            float sw = area.Width / scale, sh = area.Height / scale;
            using (var edges = new System.Drawing.Imaging.ImageAttributes())
            {
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(wallpaper, area, (wallpaper.Width - sw) / 2, (wallpaper.Height - sh) / 2,
                    sw, sh, GraphicsUnit.Pixel, edges);
            }
            if (dim)
                using (var shade = new SolidBrush(Color.FromArgb(105, 0, 0, 0))) g.FillRectangle(shade, area);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w < 2 || h < 2) return;
            var g = e.Graphics;
            var area = ClientRectangle;
            if (corner)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(hovered ? Color.FromArgb(0, 137, 123) : Color.FromArgb(54, 61, 68));
                using (var pen = new Pen(Color.White, Math.Max(1.5f, w * .045f)))
                {
                    g.DrawArc(pen, w * .37f, h * .24f, w * .26f, h * .36f, 180, 180);
                    g.DrawRectangle(pen, w * .31f, h * .42f, w * .38f, h * .32f);
                }
                return;
            }
            if (signInBackdrop != null)
            {
                PaintSignInBackdrop(g, area, signInBackdrop);
                return;
            }
            DrawWallpaper(g, area, true);
            var now = DateTime.Now;
            using (var center = new StringFormat { Alignment = StringAlignment.Center })
            using (var clock = new Font("Segoe UI", Math.Max(32, h * 0.112f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var date = new Font("Microsoft YaHei UI", Math.Max(14, h * 0.027f), GraphicsUnit.Pixel))
            {
                g.DrawString(now.ToString("HH:mm"), clock, Brushes.White, w / 2f, h * .20f, center);
                g.DrawString(now.ToString("M月d日 dddd", new System.Globalization.CultureInfo("zh-CN")),
                    date, Brushes.White, w / 2f, h * .36f, center);
            }
        }
    }

    // A later topmost window can overtake a cover without changing monitor geometry.
    // Run only while covered. Never activate, hide, or reposition another app.
    internal sealed class CoverOrder : IDisposable
    {
        delegate bool Visit(IntPtr hwnd, IntPtr data);
        delegate void WinEvent(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32")] static extern bool EnumWindows(Visit visit, IntPtr data);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module,
            WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }

        readonly List<PrivacyScreen> screens, corners;
        readonly Func<Form> password;
        readonly Timer timer = new Timer { Interval = 200 };
        readonly WinEvent onShow;
        readonly IntPtr hook;
        bool busy, disposed;

        internal CoverOrder(List<PrivacyScreen> screens, List<PrivacyScreen> corners, Func<Form> password)
        {
            this.screens = screens;
            this.corners = corners;
            this.password = password;
            // EVENT_OBJECT_SHOW, WINEVENT_OUTOFCONTEXT: delivered on our UI thread.
            // The timer also handles existing windows moving up and unavailable hooks.
            onShow = delegate(IntPtr h, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time)
            {
                if (obj == 0 && child == 0 && hwnd != IntPtr.Zero) Repair();
            };
            hook = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, onShow, 0, 0, 0);
            timer.Tick += delegate { Repair(); };
            timer.Start();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            timer.Dispose();
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            GC.KeepAlive(onShow);
        }

        static bool Shown(Form f)
        {
            return f != null && !f.IsDisposed && f.IsHandleCreated && f.Visible;
        }

        static void Raise(Form f)
        {
            // HWND_TOPMOST, NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
            if (Shown(f)) SetWindowPos(f.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x213);
        }

        internal bool Repair()
        {
            if (disposed || busy || screens.Count == 0) return false;
            busy = true;
            try
            {
                bool displaced = false;
                var pending = new Dictionary<IntPtr, Rectangle>();
                foreach (var f in screens)
                {
                    if (f.IsDisposed || !f.IsHandleCreated) return false;
                    if (!IsWindowVisible(f.Handle) || IsIconic(f.Handle))
                    {
                        ShowWindow(f.Handle, 4); // SW_SHOWNOACTIVATE
                        displaced = true;
                    }
                    pending.Add(f.Handle, f.Bounds);
                }
                var buttons = new HashSet<IntPtr>();
                foreach (var c in corners) if (Shown(c)) buttons.Add(c.Handle);
                Form prompt = password();
                bool needPrompt = Shown(prompt);
                EnumWindows(delegate(IntPtr h, IntPtr data)
                {
                    if (needPrompt && h == prompt.Handle) { needPrompt = false; return true; }
                    if (buttons.Remove(h)) { displaced |= needPrompt; return !displaced; }
                    if (pending.Remove(h))
                    {
                        displaced |= needPrompt || buttons.Count != 0;
                        return !displaced && pending.Count != 0;
                    }
                    Rect r;
                    int cloaked;
                    if (!IsWindowVisible(h) || IsIconic(h) || !GetWindowRect(h, out r) ||
                        r.Right <= r.Left || r.Bottom <= r.Top ||
                        (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0)) return true;
                    var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    foreach (var area in pending.Values)
                        if (area.IntersectsWith(rect)) { displaced = true; return false; }
                    return true;
                }, IntPtr.Zero);
                if (!displaced) return false;
                foreach (var f in screens) Raise(f);
                foreach (var c in corners) Raise(c);
                Raise(prompt);
                return true;
            }
            finally { busy = false; }
        }
    }
}
