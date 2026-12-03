using System;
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
        bool passThrough, disposingCover;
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
            passThrough = allow;
            if (!IsHandleCreated) return;
            long style = GetStyle(Handle, -20).ToInt64();
            const int mask = 0x08000000 | 0x20;
            SetStyle(Handle, -20, new IntPtr(allow ? style | mask : style & ~(long)mask));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!passThrough && e.Button == MouseButtons.Left) askPassword();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!passThrough && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
            { e.SuppressKeyPress = true; askPassword(); return; }
            base.OnKeyDown(e);
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!disposingCover && e.CloseReason == CloseReason.UserClosing)
            { e.Cancel = true; askPassword(); }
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
                g.Clear(Color.FromArgb(54, 61, 68));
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
}
