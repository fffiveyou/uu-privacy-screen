using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace UUPrivacy
{
    // Presentation only. The tray application owns the session, settings and unlock flow.
    sealed class Dashboard : Form
    {
        internal readonly ActionButton Toggle = new ActionButton("", Glyph.Shield, true);
        internal readonly Button Preview = new ActionButton("预览 15 秒", Glyph.Eye, false);
        internal readonly Button Choose = new ActionButton("选择图片", Glyph.None, false);
        internal readonly Button Follow = new ActionButton("跟随桌面", Glyph.None, false);
        internal readonly CheckBox Login = new SwitchRow("登录 Windows 后在托盘运行", Glyph.Power);
        internal readonly CheckBox HidePointer = new SwitchRow("串流时隐藏鼠标指针", Glyph.Pointer) { Checked = true };

        internal const int BaseWidth = 464, BaseHeight = 446;
        bool fullWidthAction;
        readonly Landscape header = new Landscape();
        readonly Label wallpaper = new PanelText(12.5f) { UseMnemonic = false };
        readonly Label note = new PanelText(12.5f);

        internal Dashboard()
        {
            SuspendLayout();
            DoubleBuffered = true;
            Text = "UU 远程防窥";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(BaseWidth, BaseHeight);
            Font = new Font("Microsoft YaHei UI", 10f);
            BackColor = SystemInformation.HighContrast ? SystemColors.Control : PaintKit.Canvas;
            ForeColor = SystemInformation.HighContrast ? SystemColors.ControlText : PaintKit.Ink;
            Follow.Visible = false;
            HidePointer.AccessibleDescription = "如果控制端指针也消失，请关闭此选项。";
            Choose.AccessibleName = "选择锁屏壁纸";
            Follow.AccessibleName = "跟随桌面壁纸";
            var label = new PanelText(14) { Text = "锁屏壁纸" };
            label.BackColor = wallpaper.BackColor = PaintKit.Card;
            label.ForeColor = PaintKit.TextColor;
            label.SetBounds(70, 229, 170, 21);
            wallpaper.ForeColor = note.ForeColor = PaintKit.Muted;
            note.SetBounds(46, 400, 398, 42);
            header.SetBounds(0, 0, BaseWidth, 138);
            Toggle.SetBounds(20, 156, 238, 46);
            Preview.SetBounds(270, 156, 174, 46);
            wallpaper.SetBounds(70, 251, 260, 22);
            Choose.SetBounds(340, 235, 86, 34);
            Follow.SetBounds(246, 235, 86, 34);
            Login.SetBounds(28, 288, 408, 52);
            HidePointer.SetBounds(28, 343, 408, 51);
            Controls.AddRange(new Control[] { header, Toggle, Preview, label, wallpaper,
                Choose, Follow, Login, HidePointer, note });
            ResumeLayout(true);
        }

        internal void Present(string connection, bool connected, bool covered, long? previewSeconds,
            string fileName, string tip)
        {
            bool previewing = covered && previewSeconds.HasValue;
            string title = previewing ? "防窥预览  " + previewSeconds + " 秒" : covered ? "防窥已开启" : "防窥已关闭";
            header.Present(title, connection, connected);
            Toggle.Text = previewing ? "结束预览" : covered ? "退出防窥模式" : "开启防窥";
            Toggle.GuardPreviewClick(previewing);
            fullWidthAction = covered;
            Preview.Enabled = Preview.Visible = !covered;
            Choose.Enabled = !covered;
            bool custom = !String.IsNullOrEmpty(fileName);
            Follow.Visible = custom;
            Follow.Enabled = !covered && custom;
            wallpaper.Text = custom ? fileName : "跟随桌面";
            note.Text = tip;
            LayoutActions();
            wallpaper.Width = (custom ? Follow.Left : Choose.Left) - wallpaper.Left - ScaleX(10);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Preview != null && Preview.Parent == this) LayoutActions();
        }

        void LayoutActions()
        {
            // Compute both right edges together to avoid rounding drift after DPI changes.
            int margin = ScaleX(20), split = ScaleX(270), right = ClientSize.Width - margin;
            Preview.SetBounds(split, Preview.Top, right - split, Preview.Height);
            Toggle.SetBounds(margin, Toggle.Top,
                (fullWidthAction ? right : split - ScaleX(12)) - margin, Toggle.Height);
        }

        int ScaleX(int x) { return (int)Math.Round(x * ClientSize.Width / (double)BaseWidth); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(ClientSize.Width / (float)BaseWidth, ClientSize.Height / (float)BaseHeight);
            PaintKit.Box(g, new RectangleF(20.5f, 218.5f, 423, 178), 14, PaintKit.Card, PaintKit.Line);
            using (var rule = new Pen(PaintKit.Line))
            {
                g.DrawLine(rule, 70, 286.5f, 425, 286.5f);
                g.DrawLine(rule, 70, 341.5f, 425, 341.5f);
            }
            PaintKit.Icon(g, Glyph.Picture, 46, 252, PaintKit.Accent);
            PaintKit.Icon(g, Glyph.Info, 29, 421, PaintKit.Muted);
        }
    }

    enum Glyph { None, Shield, Eye, Picture, Power, Pointer, Info }

    static class PaintKit
    {
        internal static readonly Color Ink = Color.FromArgb(20, 50, 56);
        internal static readonly Color Canvas = Color.FromArgb(244, 248, 248);
        internal static readonly Color Green = Color.FromArgb(0, 116, 105);
        internal static Color TextColor { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Ink; } }
        internal static Color Muted { get { return SystemInformation.HighContrast ? SystemColors.ControlText : Color.FromArgb(80, 105, 114); } }
        internal static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Green; } }
        internal static Color Line { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(222, 232, 232); } }
        internal static Color Card { get { return SystemInformation.HighContrast ? SystemColors.Window : Color.White; } }

        internal static void Caption(Graphics g, string text, Color color, float size, RectangleF area,
            bool center = false, bool bold = false)
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var f = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags = StringFormatFlags.NoWrap;
                format.Alignment = center ? StringAlignment.Center : StringAlignment.Near;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, f, brush, area, format);
            }
        }

        internal static void Box(Graphics g, RectangleF r, float radius, Color fill, Color outline)
        {
            float d = radius * 2;
            using (var shape = new GraphicsPath())
            {
                shape.AddArc(r.X, r.Y, d, d, 180, 90);
                shape.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                shape.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                shape.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                shape.CloseFigure();
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, shape);
                if (!outline.IsEmpty) using (var pen = new Pen(outline)) g.DrawPath(pen, shape);
            }
        }

        internal static void Icon(Graphics g, Glyph glyph, float x, float y, Color color)
        {
            var state = g.Save();
            g.TranslateTransform(x, y);
            using (var p = new Pen(color, 1.65f))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                switch (glyph)
                {
                    case Glyph.Shield:
                        g.DrawLines(p, new Point[] { new Point(-7,-5), new Point(0,-8), new Point(7,-5) });
                        g.DrawBezier(p, -7,-5, -7,3, -6,5, 0,8);
                        g.DrawBezier(p, 7,-5, 7,3, 6,5, 0,8);
                        g.DrawLines(p, new Point[] { new Point(-3,0), new Point(-1,2), new Point(3,-2) });
                        break;
                    case Glyph.Eye:
                        g.DrawBezier(p, -9,0, -4,-8, 4,-8, 9,0);
                        g.DrawBezier(p, -9,0, -4,8, 4,8, 9,0);
                        g.DrawEllipse(p, -2.4f,-2.4f,4.8f,4.8f);
                        break;
                    case Glyph.Picture:
                        Box(g, new RectangleF(-8,-7,16,14), 2, Card, color);
                        g.DrawLines(p, new Point[] { new Point(-7,4),new Point(-2,-1),new Point(1,2),new Point(4,-1),new Point(7,2) });
                        g.FillEllipse(p.Brush, 1,-5,3,3);
                        break;
                    case Glyph.Power:
                        g.DrawArc(p, -7,-7,14,14, -52,284);
                        g.DrawLine(p, 0,-9,0,-1);
                        break;
                    case Glyph.Pointer:
                        g.DrawPolygon(p, new Point[] { new Point(-7,-8),new Point(8,-2),new Point(2,0),new Point(6,6),
                            new Point(3,8),new Point(-1,2),new Point(-3,7) });
                        break;
                    case Glyph.Info:
                        p.Width = 1.35f;
                        g.DrawEllipse(p, -7,-7,14,14);
                        g.FillEllipse(p.Brush, -1,-4,2,2);
                        g.DrawLine(p, 0,0,0,3);
                        break;
                }
            }
            g.Restore(state);
        }
    }

    sealed class PanelText : Label
    {
        readonly float size;
        internal PanelText(float size) { this.size = size; }
        protected override void OnPaint(PaintEventArgs e)
        {
            PaintKit.Caption(e.Graphics, Text, ForeColor, size * Parent.ClientSize.Width / (float)Dashboard.BaseWidth, ClientRectangle);
        }
    }

    sealed class ActionButton : Button
    {
        readonly Glyph glyph;
        readonly bool primary;
        bool over, down;

        System.Diagnostics.Stopwatch previewAge;

        // The expanded toggle covers the old preview button. Ignore a second
        // activation within the system double-click interval, not later ticks.
        internal void GuardPreviewClick(bool previewing)
        {
            if (!previewing) previewAge = null;
            else if (previewAge == null) previewAge = System.Diagnostics.Stopwatch.StartNew();
        }

        protected override void OnClick(EventArgs e)
        {
            if (previewAge != null && previewAge.ElapsedMilliseconds <= SystemInformation.DoubleClickTime) return;
            base.OnClick(e);
        }

        internal ActionButton(string text, Glyph glyph, bool primary)
        {
            Text = text;
            this.glyph = glyph;
            this.primary = primary;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = true;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) { down = false; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            var g = e.Graphics;
            bool compact = glyph == Glyph.None;
            g.Clear(compact ? PaintKit.Card : PaintKit.Canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = primary ? PaintKit.Green : Color.White;
            Color fg = primary ? Color.White : PaintKit.Ink;
            Color line = primary ? Color.Empty : Color.FromArgb(198, 215, 216);
            if (!Enabled) { bg = Color.FromArgb(243, 247, 247); fg = PaintKit.Muted; line = PaintKit.Line; }
            else if (over)
            {
                bg = primary ? (down ? Color.FromArgb(0,77,71) : Color.FromArgb(0,96,88))
                    : (down ? Color.FromArgb(207,236,231) : Color.FromArgb(234,248,245));
                if (!primary) line = PaintKit.Green;
            }
            float scale = Height / (compact ? 34f : 46f);
            PaintKit.Box(g, new RectangleF(.5f, .5f, Width-1, Height-1), scale * (compact ? 8 : 11), bg, line);
            float gap = compact ? 0 : 27*scale;
            float size = scale * (compact ? 13 : 15);
            if (!compact)
            {
                using (var f = new Font("Microsoft YaHei UI", size, primary ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    float width = g.MeasureString(Text, f, Width, StringFormat.GenericTypographic).Width;
                    var state = g.Save();
                    g.ScaleTransform(scale, scale);
                    PaintKit.Icon(g, glyph, (Width-width-gap)/(2*scale) + 9, 23, fg);
                    g.Restore(state);
                }
            }
            PaintKit.Caption(g, Text, fg, size, new RectangleF(gap, 0, Width-gap, Height), true, primary);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-5,-5), fg, bg);
        }
    }

    // Retain CheckBox semantics, keyboard handling, and accessibility state.
    sealed class SwitchRow : CheckBox
    {
        readonly Glyph glyph;
        internal SwitchRow(string text, Glyph glyph)
        {
            this.glyph = glyph;
            Text = text;
            BackColor = PaintKit.Card;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            AccessibleName = text;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            var g = e.Graphics;
            float s = Width / 408f;
            g.Clear(PaintKit.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.TranslateTransform(0, Height * .5f);
            g.ScaleTransform(s, s);
            PaintKit.Icon(g, glyph, 18, 0, PaintKit.Green);
            PaintKit.Box(g, new RectangleF(359,-11,39,22), 11, Checked ? PaintKit.Green : Color.FromArgb(115,135,143), Color.Empty);
            g.FillEllipse(Brushes.White, Checked ? 379 : 362, -8, 16, 16);
            g.Restore(state);
            PaintKit.Caption(g, Text, PaintKit.Ink, 14*s, new RectangleF(42*s, 0, 302*s, Height));
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-4,-5));
        }
    }

    // A single cached illustration per window size. No wallpaper access or animation.
    sealed class Landscape : Control
    {
        Bitmap scene;
        string title = "", connection = "";
        bool connected;
        internal Landscape()
        {
            DoubleBuffered = ResizeRedraw = true;
            AccessibleRole = AccessibleRole.StaticText;
            TabStop = false;
        }

        internal void Present(string heading, string link, bool online)
        {
            if (title == heading && connection == link && connected == online) return;
            title = heading; connection = link; connected = online;
            AccessibleName = title + "，" + connection;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && scene != null) { scene.Dispose(); scene = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool contrast = SystemInformation.HighContrast;
            var g = e.Graphics;
            if (contrast) g.Clear(SystemColors.Window);
            else
            {
                if (scene == null || scene.Size != ClientSize)
                {
                    if (scene != null) scene.Dispose();
                    scene = new Bitmap(Width, Height);
                    using (var image = Graphics.FromImage(scene))
                    {
                        image.ScaleTransform(Width / 464f, Height / 138f);
                        DrawScene(image);
                    }
                }
                g.DrawImageUnscaled(scene, 0, 0);
            }
            g.ScaleTransform(Width / 464f, Height / 138f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            PaintKit.Icon(g, Glyph.Shield, 33, 31, PaintKit.Accent);
            using (var brand = new Font("Microsoft YaHei UI", 13, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var heading = new Font("Microsoft YaHei UI", 27, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var caption = new Font("Microsoft YaHei UI", 13, GraphicsUnit.Pixel))
            using (var green = new SolidBrush(PaintKit.Accent))
            using (var ink = new SolidBrush(PaintKit.TextColor))
            using (var slate = new SolidBrush(contrast ? SystemColors.WindowText : Color.FromArgb(59, 87, 94)))
            using (var dot = new SolidBrush(connected || contrast ? PaintKit.Accent : Color.FromArgb(116, 142, 148)))
            {
                g.DrawString("UU 远程防窥", brand, green, 45, 21);
                g.DrawString(title, heading, ink, 19, 46);
                g.FillEllipse(dot, 26, 99, 8, 8);
                g.DrawString(connection, caption, slate, 40, 93);
            }
        }

        static Color Rgb(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        static void DrawScene(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var sky = new LinearGradientBrush(new Rectangle(0,-1,464,112), Rgb(0xA4D9D6), Rgb(0xFEFBE7), 90f))
                g.FillRectangle(sky, 0, 0, 464, 111);
            using (var sun = new SolidBrush(Rgb(0xFFFBE6))) g.FillEllipse(sun, 320, 19, 38, 38);
            var rng = new Random(315);
            Ridge(g, rng, 0x8BC3BE, 0xD7E9DB, 107, 0, 150,95,204,82,245,55,259,60,281,49,317,75,355,55,372,66,412,43,465,69);
            Ridge(g, rng, 0x5DA5A5, 0xC3E3D7, 107, 0, 211,78,261,69,279,76,296,73,332,88,381,70,432,39,465,50);
            Ridge(g, rng, 0x318986, 0xAFD6C8, 107, 3, 290,104,324,94,362,87,396,72,408,71,440,56,465,41);
            Ridge(g, rng, 0x4F9894, 0xADCDC2, 107, 4, 96,77,174,51,216,67,246,87,294,97,319,106);
            using (var water = new LinearGradientBrush(new Rectangle(0,106,464,34), Rgb(0xB4DFD6), Rgb(0x70BFBD), 90f))
                g.FillRectangle(water, 0, 107, 464, 32);
            using (var glint = new Pen(Color.FromArgb(150,255,252,220), .8f))
            {
                for (int i = 0; i < 76; i++)
                {
                    int x = rng.Next(210,415), y = rng.Next(107,137);
                    if (i < 26) x = 343 + rng.Next(-19,16);
                    g.DrawLine(glint, x, y, x+rng.Next(2,20), y);
                }
            }
            Ridge(g, rng, 0x267674, 0x66A29B, 110, 9, 342,109,359,103,379,101,396,93,422,77,437,78,465,65);
            Ridge(g, rng, 0x367B7B, 0x64A19C, 117, 8, 105,64,172,71,227,99,263,105,281,116);
            Ridge(g, rng, 0x14565C, 0x296D6D, 140, 16, 302,143,355,128,377,122,401,118,436,102,465,94);
            using (var trees = new SolidBrush(Rgb(0x154F54)))
            {
                Pine(g, rng, trees, 404, 122, 45);
                Pine(g, rng, trees, 426, 121, 70);
                Pine(g, rng, trees, 445, 117, 49);
                Pine(g, rng, trees, 459, 113, 83);
                Ridge(g, rng, 0x154F54, 0x12454B, 140, 15, 350,140,397,132,422,119,465,104);
            }
            using (var veil = new LinearGradientBrush(new Rectangle(-1,0,302,138), Rgb(0xEFF8F6), Color.Transparent, 0f))
            {
                veil.InterpolationColors = new ColorBlend {
                    Colors = new Color[] { Rgb(0xEFF8F6), Rgb(0xEAF7F4), Color.FromArgb(210,228,246,240), Color.FromArgb(0,232,247,245) },
                    Positions = new float[] {0f, .38f, .61f, 1f}
                };
                g.FillRectangle(veil, 0, 0, 300, 138);
            }
            using (var bird = new Pen(Rgb(0x346666), 1.3f))
            {
                g.DrawBezier(bird, 277,29, 281,29, 282,30, 284,32);
                g.DrawBezier(bird, 284,32, 285,29, 287,27, 291,26);
                g.DrawBezier(bird, 297,39, 300,39, 301,40, 302,41);
                g.DrawBezier(bird, 302,41, 303,39, 304,38, 307,37);
            }
        }

        static void Ridge(Graphics g, Random rng, int top, int baseColor, int bottom, int pines, params int[] xy)
        {
            int left = xy[0], right = xy[xy.Length-2], min = bottom;
            var points = new PointF[right - left + 3];
            float noise = 0;
            for (int x = left, i = 2; x <= right; ++x)
            {
                if (x > xy[i]) i += 2;
                float t = (x - xy[i-2]) / (float)(xy[i] - xy[i-2]);
                noise = noise * .82f + (float)rng.NextDouble() * 1.5f - .75f;
                float y = xy[i-1] * (1-t) + xy[i+1] * t + noise;
                points[x-left] = new PointF(x, y);
                min = Math.Min(min, (int)y);
            }
            points[points.Length-2] = new PointF(right, bottom);
            points[points.Length-1] = new PointF(left, bottom);
            using (var fill = new LinearGradientBrush(new Rectangle(left,min-pines,right-left,bottom-min+pines+1),
                Rgb(top), Rgb(baseColor), 90f))
            {
                g.FillPolygon(fill, points);
                if (pines > 0) for (int i = 0; i <= right - left; i += rng.Next(1,4))
                    Pine(g, rng, fill, left+i, points[i].Y + 1, rng.Next(2,pines+1));
            }
        }

        static void Pine(Graphics g, Random rng, Brush brush, float x, float bottom, float height)
        {
            float top = bottom-height;
            g.FillRectangle(brush, x-height*.012f, top + height*.06f, height*.024f, height*.95f);
            for (int i = 0; i < 9; i++)
            {
                float y = top + height*i*.085f;
                float w = Math.Max(1f, height * (.039f+i*.018f));
                var row = new PointF[7];
                row[0] = new PointF(x, y);
                for (int j = 1; j <= 6; j++)
                {
                    float side = j < 4 ? -1 : 1;
                    float span = (Math.Abs(3.5f - j)+.5f) / 3;
                    row[j] = new PointF(x + side*w*span*(float)(.77+rng.NextDouble()*.6),
                        y + height*(.14f + .085f*span + .043f*(float)rng.NextDouble()));
                }
                g.FillPolygon(brush, row);
            }
        }
    }
}
