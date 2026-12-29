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
        internal readonly ActionButton Toggle = new ActionButton("", Glyph.Lock, true);
        internal readonly Button Preview = new ActionButton("预览 15 秒", Glyph.Eye);
        internal readonly Button Choose = new ActionButton("选择图片");
        internal readonly Button Follow = new ActionButton("跟随桌面");
        internal readonly CheckBox Login = new SwitchRow("开机自启动", "登录 Windows 后在托盘运行", Glyph.Power);
        internal readonly CheckBox HidePointer = new SwitchRow("串流时隐藏指针", "若控制端指针消失，请关闭此项", Glyph.Pointer) { Checked = true };

        readonly Landscape header = new Landscape();
        readonly PanelText label = new PanelText(15.5f, true) { Text = "锁屏壁纸" };
        readonly PanelText wallpaper = new PanelText(PaintKit.DescriptionSize) { UseMnemonic = false };
        readonly PanelText note = new PanelText(13f) { Wrap = true };
        bool covered, custom, warning;
        Rectangle card;
        internal int TextStart { get { return label.Left; } }
        internal float Density { get; private set; }

        internal Dashboard()
        {
            SuspendLayout();
            DoubleBuffered = ResizeRedraw = true;
            Text = "UU 远程防窥";
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 10f);
            Density = 1;
            ClientSize = new Size(472, 484);
            Follow.Visible = false;
            Choose.AccessibleName = "选择防窥壁纸";
            Follow.AccessibleName = "跟随桌面壁纸";
            // Visual and keyboard order must agree when the restore button appears.
            Controls.AddRange(new Control[] { header, Toggle, Preview, label, wallpaper,
                Follow, Choose, Login, HidePointer, note });
            for (int i = 0; i < Controls.Count; i++) Controls[i].TabIndex = i;
            SetColors();
            ResumeLayout(true);
        }

        void SetColors()
        {
            BackColor = PaintKit.Canvas;
            ForeColor = label.ForeColor = PaintKit.TextColor;
            label.BackColor = wallpaper.BackColor = Login.BackColor = HidePointer.BackColor = PaintKit.Card;
            wallpaper.ForeColor = PaintKit.Muted;
            note.ForeColor = warning ? PaintKit.Warning : PaintKit.Muted;
        }
        protected override void OnSystemColorsChanged(EventArgs e)
        {
            base.OnSystemColorsChanged(e);
            SetColors();
            Invalidate(true);
        }

        // WinForms on .NET Framework may not rescale owner-drawn controls on monitor changes.
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr window);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { FitDisplay((int)GetDpiForWindow(Handle)); }
            catch (EntryPointNotFoundException) { FitDisplay(96); }
        }
        protected override void WndProc(ref Message m)
        {
            const int WM_DPICHANGED = 0x02E0;
            base.WndProc(ref m);
            if (m.Msg == WM_DPICHANGED && IsHandleCreated) FitDisplay((int)(m.WParam.ToInt64() & 0xffff));
        }
        void FitDisplay(int dpi)
        {
            FitDpi(dpi);
            var area = Screen.FromHandle(Handle).WorkingArea;
            // The phone panel opens with a 20 px inset from the working area.
            Size = new Size(Math.Min(Width, area.Width-24), Math.Min(Height, area.Height-24));
        }
        internal void FitDpi(int dpi)
        {
            if (dpi < 96 || Density == 0) return;
            float old = Density;
            var size = ClientSize;
            Density = dpi / 96f;
            SuspendLayout();
            MinimumSize = MaximumSize = Size.Empty;
            MinimumSize = SizeFromClientSize(new Size(Px(360), Px(400)));
            MaximumSize = SizeFromClientSize(new Size(Px(680), Px(620)));
            ClientSize = new Size(Px(size.Width / old), Px(size.Height / old));
            ResumeLayout(true);
            Invalidate(true);
        }

        internal void Present(string connection, bool connected, bool active, long? previewSeconds,
            string fileName, string tip, int screens = 0, bool recovering = false, bool alert = false)
        {
            bool previewing = active && previewSeconds.HasValue;
            bool hasImage = !String.IsNullOrEmpty(fileName);
            bool layoutChanged = covered != active || custom != hasImage;
            covered = active;
            custom = hasImage;
            warning = recovering || alert;
            var mode = recovering ? Scene.Recovering : previewing ? Scene.Preview : active ? Scene.Active : Scene.Idle;
            header.Present(mode, connection, connected, previewSeconds, screens);
            Toggle.Text = previewing ? "结束预览" : active ? "退出防窥模式" : "开启防窥";
            Toggle.Symbol = previewing ? Glyph.Stop : active ? Glyph.Unlock : Glyph.Lock;
            Toggle.GuardPreviewClick(previewing);
            if (active && Preview.Focused) Toggle.Select();
            Preview.Enabled = Preview.Visible = !active;
            Choose.Enabled = !active;
            Follow.Visible = hasImage;
            Follow.Enabled = !active && hasImage;
            wallpaper.Text = hasImage ? fileName : "跟随桌面";
            note.ForeColor = warning ? PaintKit.Warning : PaintKit.Muted;
            note.Text = tip;
            if (layoutChanged) PerformLayout();
        }

        int Px(float value) { return (int)Math.Round(value * Density); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (note == null || note.Parent != this || Density == 0) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            bool narrow = w < Px(420);
            int edge = Px(narrow ? 14 : 20), gap = Px(10), right = w-edge;
            int padding = Px(narrow ? 12 : 16);
            int icon = Px(narrow ? 38 : 46);
            int footer = Px(narrow ? 58 : 54);
            // Share spare height between the artwork and the settings rows, keeping large hit areas.
            float extra = Math.Max(0, h / Density - 400);
            int banner = Px(104 + Math.Min(74, extra * .43f));
            int space = Px(Math.Min(20, 10 + extra / 14));
            int action = Px(Math.Min(52, 44 + extra / 21));
            int split = right - (int)Math.Round((right-edge-gap)*.404);
            header.SetBounds(0, 0, w, banner);
            Preview.SetBounds(split, banner+space, right-split, action);
            Toggle.SetBounds(edge, Preview.Top, (covered ? right : split-gap)-edge, action);

            card = Rectangle.FromLTRB(edge, Preview.Bottom+space, right, h-footer);
            int row = (card.Height-Px(6))/3, cut = card.Bottom-2*row;
            int imageCenter = (card.Top+cut)/2, buttonWidth = Px(narrow ? 74 : 88);
            int buttonHeight = Px(44);
            Choose.SetBounds(right-padding-buttonWidth, imageCenter-buttonHeight/2, buttonWidth, buttonHeight);
            Follow.SetBounds(Choose.Left-Px(8)-buttonWidth, Choose.Top, buttonWidth, buttonHeight);
            int textLeft = edge+padding+icon;
            int textWidth = (custom ? Follow.Left : Choose.Left)-textLeft-Px(6);
            label.SetBounds(textLeft, imageCenter-Px(23), textWidth, Px(23));
            wallpaper.SetBounds(textLeft, imageCenter+Px(1), textWidth, Px(22));
            int inset = Px(5);
            Login.SetBounds(edge+inset, cut+inset, card.Width-2*inset, row-2*inset);
            HidePointer.SetBounds(Login.Left, Login.Top+row, Login.Width, Login.Height);
            note.SetBounds(edge+Px(26), card.Bottom+Px(3), card.Width-Px(26), footer-Px(6));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(Density, Density);
            float x = card.X/Density, y = card.Y/Density, w = card.Width/Density;
            PaintKit.Box(g, new RectangleF(x+.5f, y+.5f, w-1, card.Height/Density-1), 16, PaintKit.Card, PaintKit.Line);
            using (var rule = new Pen(PaintKit.Line))
                foreach (var c in new[] { Login, HidePointer })
                {
                    float cut = c.Top/Density-5;
                    g.DrawLine(rule, label.Left/Density, cut, x+w-16, cut);
                }
            float tileX = label.Left/Density - (ClientSize.Width < Px(420) ? 22 : 29);
            PaintKit.Tile(g, Glyph.Picture, tileX, (label.Top+wallpaper.Bottom)/(2*Density));
            PaintKit.Icon(g, Glyph.Info, x+10, (note.Top+note.Height*.5f)/Density, note.ForeColor);
        }
    }

    enum Scene { Idle, Active, Preview, Recovering }
    enum Glyph { None, Lock, Unlock, Stop, Eye, Picture, Power, Pointer, Info, Monitor }
    static class PaintKit
    {
        internal const float DescriptionSize = 14f;
        internal static readonly Color Ink = Color.FromArgb(19, 43, 57);
        internal static Color Canvas { get { return SystemInformation.HighContrast ? SystemColors.Control : Color.FromArgb(242, 246, 248); } }
        internal static Color Warning { get { return SystemInformation.HighContrast ? SystemColors.ControlText : Color.FromArgb(142,63,14); } }
        internal static Color Soft { get { return SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(227, 245, 241); } }
        internal static readonly Color Green = Color.FromArgb(0, 112, 100);
        internal static Color TextColor { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Ink; } }
        internal static Color Muted { get { return SystemInformation.HighContrast ? SystemColors.ControlText : Color.FromArgb(67, 92, 104); } }
        internal static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Green; } }
        internal static Color Line { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(222, 232, 232); } }
        internal static Color Card { get { return SystemInformation.HighContrast ? SystemColors.Window : Color.White; } }

        internal static void Caption(Graphics g, string text, Color color, float size, RectangleF area,
            bool center = false, bool bold = false, bool wrap = false)
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var f = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags = wrap ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap;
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

        internal static void FocusRing(Graphics g, Control c, float scale, Color color)
        {
            using (var p = new Pen(color, 2*scale))
                g.DrawRectangle(p, 4*scale, 4*scale, c.Width-8*scale, c.Height-8*scale);
        }

        internal static void Tile(Graphics g, Glyph glyph, float x, float y)
        {
            Box(g, new RectangleF(x-16, y-16, 32, 32), 10, Soft, Color.Empty);
            Icon(g, glyph, x, y, Accent);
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
                    case Glyph.Monitor:
                        g.DrawRectangle(p,-8,-6,16,11);
                        g.DrawLine(p,0,5,0,8);
                        g.DrawLine(p,-4,8,4,8);
                        break;
                    case Glyph.Lock:
                    case Glyph.Unlock:
                        g.DrawArc(p, -4.5f,-8.5f,9,9,180,glyph == Glyph.Unlock ? 141 : 180);
                        g.DrawLine(p,-4.5f,-4,-4.5f,-2);
                        if (glyph == Glyph.Lock) g.DrawLine(p,4.5f,-4,4.5f,-2);
                        g.DrawRectangle(p,-7,-2,14,10);
                        g.DrawLine(p,0,2,0,4);
                        break;
                    case Glyph.Stop:
                        g.DrawEllipse(p,-8,-8,16,16);
                        g.FillRectangle(p.Brush,-3,-3,6,6);
                        break;
                    case Glyph.Eye:
                        g.DrawBezier(p, -9,0, -4,-8, 4,-8, 9,0);
                        g.DrawBezier(p, -9,0, -4,8, 4,8, 9,0);
                        g.DrawEllipse(p, -2.4f,-2.4f,4.8f,4.8f);
                        break;
                    case Glyph.Picture:
                        g.DrawRectangle(p, -8,-7,16,14);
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
        readonly bool bold;
        internal bool Wrap;
        internal PanelText(float size, bool bold = false)
        {
            this.size = size;
            this.bold = bold;
            UseMnemonic = false;
            DoubleBuffered = ResizeRedraw = true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            PaintKit.Caption(e.Graphics, Text, ForeColor, size * ((Dashboard)Parent).Density,
                ClientRectangle, false, bold, Wrap);
        }
    }

    sealed class ActionButton : Button
    {
        Glyph glyph;
        internal Glyph Symbol
        {
            set { if (glyph != value) { glyph = value; Invalidate(); } }
        }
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

        internal ActionButton(string text, Glyph glyph = Glyph.None, bool primary = false)
        {
            Text = text;
            this.glyph = glyph;
            this.primary = primary;
            DoubleBuffered = ResizeRedraw = true;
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
            float s = ((Dashboard)Parent).Density;
            bool exit = glyph == Glyph.Unlock;
            bool stop = glyph == Glyph.Stop;
            Color bg = exit ? Color.FromArgb(24,51,70) : stop ? Color.FromArgb(139,69,14) :
                primary ? PaintKit.Green : Color.White;
            Color fg = primary ? Color.White : PaintKit.Ink;
            Color line = primary ? Color.Empty : Color.FromArgb(185, 204, 210);
            if (!Enabled) { bg = PaintKit.Canvas; fg = PaintKit.Muted; line = PaintKit.Line; }
            else if (over || down)
            {
                bg = primary ? ControlPaint.Dark(bg, down ? .32f : .12f)
                    : (down ? Color.FromArgb(207,236,231) : PaintKit.Soft);
                if (!primary) line = PaintKit.Green;
            }
            PaintKit.Box(g, new RectangleF(.5f, .5f, Width-1, Height-1), s * (compact ? 10 : 12), bg, line);
            float gap = compact ? 0 : 27*s;
            float size = s * (compact ? 13 : 15);
            if (!compact)
            {
                using (var f = new Font("Microsoft YaHei UI", size, primary ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    float width = g.MeasureString(Text, f, Width, StringFormat.GenericTypographic).Width;
                    var state = g.Save();
                    g.ScaleTransform(s, s);
                    PaintKit.Icon(g, glyph, (Width-width-gap)/(2*s) + 9, Height/(2*s), fg);
                    g.Restore(state);
                }
            }
            PaintKit.Caption(g, Text, fg, size, new RectangleF(gap, 0, Width-gap, Height), true, primary);
            if (Focused && ShowFocusCues) PaintKit.FocusRing(g, this, s, primary ? fg : PaintKit.Green);
        }
    }

    sealed class SwitchRow : CheckBox
    {
        readonly Glyph glyph;
        bool over, pressed;
        internal SwitchRow(string text, string description, Glyph glyph)
        {
            this.glyph = glyph;
            Text = AccessibleName = text;
            AccessibleDescription = description;
            Cursor = Cursors.Hand;
            DoubleBuffered = ResizeRedraw = true;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) { pressed = false; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; base.OnMouseUp(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
            var g = e.Graphics;
            var parent = (Dashboard)Parent;
            float s = parent.Density, w = Width/s, h = Height/s;
            float text = (parent.TextStart-Left)/s;
            bool narrow = parent.ClientSize.Width < Math.Round(420*s);
            float end = w-(narrow ? 7 : 11);
            g.Clear(PaintKit.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.ScaleTransform(s, s);
            if (over || pressed) PaintKit.Box(g, new RectangleF(0,0,w,h), 10, pressed ? PaintKit.Soft : PaintKit.Canvas, Color.Empty);
            PaintKit.Tile(g, glyph, text-(narrow ? 22 : 29), h/2);
            PaintKit.Box(g, new RectangleF(end-42,h/2-12,42,24), 12,
                Checked ? PaintKit.Green : Color.FromArgb(110,130,141), Color.Empty);
            g.FillEllipse(Brushes.White, end-(Checked ? 21 : 39), h/2-9, 18,18);
            float available = end-50-text;
            PaintKit.Caption(g, Text, PaintKit.Ink, 15.5f, new RectangleF(text,h/2-23,available,23), false,true);
            PaintKit.Caption(g, AccessibleDescription, PaintKit.Muted, PaintKit.DescriptionSize, new RectangleF(text,h/2+1,available,22));
            g.Restore(state);
            if (Focused && ShowFocusCues) PaintKit.FocusRing(g, this, s, PaintKit.Green);
        }
    }

    sealed class Landscape : Control
    {
        Bitmap scene;
        Scene mode;
        string title = "", detail = "", connection = "";
        bool connected;
        long? remaining;

        internal Landscape()
        {
            DoubleBuffered = ResizeRedraw = true;
            AccessibleRole = AccessibleRole.StaticText;
            TabStop = false;
        }

        internal void Present(Scene next, string link, bool online, long? seconds, int screens)
        {
            string caption = next == Scene.Preview ? "倒计时结束后自动退出预览" :
                next == Scene.Active ? (screens > 0 ? "遮罩已覆盖 " + screens + " 块屏幕" : "本机正在显示防窥画面") :
                next == Scene.Recovering ? "部分屏幕可能未被遮挡" : "开启后，本机将显示防窥壁纸";
            if (mode == next && connection == link && connected == online && remaining == seconds && caption == detail) return;
            if (mode != next && scene != null) { scene.Dispose(); scene = null; }
            mode = next;
            connection = link;
            connected = online;
            remaining = seconds;
            title = mode == Scene.Active ? "防窥已开启" : mode == Scene.Preview ? "防窥预览中" :
                mode == Scene.Recovering ? "遮罩恢复中" : "防窥已关闭";
            detail = caption;
            AccessibleName = title + (seconds.HasValue ? "，剩余 " + seconds + " 秒" : "") + "，" + detail + "，" + link;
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
            bool dark = mode == Scene.Active;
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
            float s = ((Dashboard)Parent).Density, w = Width/s, h = Height/s;
            g.ScaleTransform(s, s);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = w < 420 ? 18 : 24;
            float gap = Math.Min(40, (h-30)/2.45f);
            Color heading = contrast ? SystemColors.WindowText : dark ? Color.White :
                mode == Scene.Idle ? PaintKit.Ink : Rgb(0x643115);
            Color sub = contrast ? heading : dark ? Rgb(0xCBEBEF) :
                mode == Scene.Idle ? Rgb(0x365862) : Rgb(0x734322);
            Color status = contrast ? heading : !connected ? sub : dark ? Rgb(0x99F4DD) : Rgb(0x075E55);

            float top = h/2-gap;
            var saved = g.Save();
            g.TranslateTransform(x+9,top);
            g.ScaleTransform(.86f,.86f);
            PaintKit.Icon(g,Glyph.Monitor,0,0,status);
            g.Restore(saved);
            PaintKit.Caption(g, connection, status, 13, new RectangleF(x+24,top-13,w-x-40,26), false,true);
            float titleSize = w < 400 ? 26 : 29;
            PaintKit.Caption(g, title, heading, titleSize, new RectangleF(x-1,h/2-22,w-x-110,44), false,true);
            if (mode == Scene.Active)
            {
                // Keep the lock next to the full-width Chinese heading, independent of the action below.
                var icon = g.Save();
                g.TranslateTransform(x + title.Length*titleSize + 20, h/2);
                g.ScaleTransform(1.28f,1.28f);
                PaintKit.Icon(g, Glyph.Lock, 0, 0, contrast ? heading : Rgb(0x99F4DD));
                g.Restore(icon);
            }
            PaintKit.Caption(g, detail, sub, 13.5f, new RectangleF(x,h/2+gap-13,w-x-93,26));
            if (remaining.HasValue)
            {
                float cx = w*.805f, cy = h/2, r = Math.Min(40,h*.31f);
                using (var fill = new SolidBrush(contrast ? SystemColors.Window : Rgb(0xFFF9ED)))
                    g.FillEllipse(fill,cx-r-3,cy-r-3,r*2+6,r*2+6);
                using (var track = new Pen(contrast ? SystemColors.GrayText : Rgb(0xF1D9B9),4))
                using (var arc = new Pen(contrast ? heading : Rgb(0xAD520F),4))
                {
                    g.DrawEllipse(track,cx-r,cy-r,2*r,2*r);
                    arc.StartCap = arc.EndCap = LineCap.Round;
                    g.DrawArc(arc,cx-r,cy-r,2*r,2*r,-90,24f*Math.Min(15,Math.Max(0,remaining.Value)));
                }
                PaintKit.Caption(g,remaining+" 秒",heading,r < 36 ? 15 : 18,
                    new RectangleF(cx-r,cy-18,2*r,36),true,true);
            }
        }

        static Color Rgb(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }
        int Tone(int day, int night, int dusk)
        {
            return mode == Scene.Idle ? day : mode == Scene.Active ? night : dusk;
        }

        const int Shore = 100;

        // Both passes use the same silhouette. Only the reflection is compressed.
        void DrawRanges(Graphics g)
        {
            var peaks = new Random(315);
            Ridge(g, peaks, Tone(0x80BEBE,0x4074A5,0xD6885C), Tone(0xF9F7DB,0x99DDD1,0xFFE2A4),
                Shore,0, 151,84,209,62,229,67,257,49,266,51,285,39,309,62,320,64,344,79,378,53,391,57,415,36,465,52);
            Ridge(g, peaks, Tone(0x599DA5,0x214F79,0xBC6054), Tone(0xDAECE0,0x54A7B1,0xFFC17F),
                Shore,0, 201,71,243,61,258,67,267,66,306,79,323,76,344,69,367,62,404,44,411,48,445,29,465,39);
            Ridge(g, peaks, Tone(0x237F83,0x153958,0x884455), Tone(0xA3CDC2,0x41919B,0xE08664),
                Shore,3, 282,100,325,89,346,76,362,75,399,60,408,61,435,47,463,39,465,42);
            Ridge(g, peaks, Tone(0x368888,0x153757,0xA65642), Tone(0x90C7BD,0x36768B,0xEF9C69),
                Shore,4, 94,76,172,53,201,68,223,70,237,78,250,80,266,90,298,95,321,100);
        }

        void DrawLake(Graphics g)
        {
            var reflection = g.Save();
            g.SetClip(new Rectangle(0,Shore,464,139-Shore), CombineMode.Intersect);
            g.TranslateTransform(0,Shore);
            g.ScaleTransform(1,-.56f);
            g.TranslateTransform(0,-Shore);
            DrawRanges(g);
            g.Restore(reflection);

            var surface = Rgb(Tone(0xB3E2DA,0x53A9B2,0xFFCA85));
            var deep = Rgb(Tone(0x287D88,0x082945,0xA74F4E));
            using (var water = new LinearGradientBrush(new Rectangle(0,Shore-1,464,41),
                Color.FromArgb(75,surface), Color.FromArgb(213,deep), 90f))
                g.FillRectangle(water, 0, Shore, 464, 39);

            var ripple = new Random(24);
            var light = Rgb(Tone(0xFFFBE0,0xBAFFF9,0xFFF2B7));
            using (var line = new Pen(light,.7f))
            {
                for (int i = 0; i < 140; i++)
                {
                    float y = ripple.Next(Shore,138);
                    float x = ripple.Next(202,407);
                    line.Color = Color.FromArgb(ripple.Next(32,105), i%3 == 0 ? deep : light);
                    g.DrawLine(line, x,y, x+ripple.Next(2,20),y);
                }
                // Broken highlights spread towards the near shore.
                for (int i = 0; i < 40; i++)
                {
                    float depth = i/40f;
                    float y = Shore + i*.93f;
                    float x = 341 - 15*depth + ripple.Next(-6,7)*(1+depth);
                    float half = (float)(1+ripple.NextDouble()*7)*(1+depth);
                    line.Color = Color.FromArgb(ripple.Next(80,245),light);
                    g.DrawLine(line,x-half,y,x+half,y);
                }
            }
        }

        void DrawScene(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var sky = new LinearGradientBrush(new Rectangle(0,-1,464,140),
                Rgb(Tone(0x8ACCD5,0x0D204A,0xF49268)), Rgb(Tone(0xFFF6D8,0x72DACF,0xFFE5A8)), 90f))
                g.FillRectangle(sky,0,0,464,139);
            if (mode == Scene.Active)
            {
                var stars = new Random(27);
                using (var starlight = new SolidBrush(Color.White))
                for (int i = 0; i < 75; i++)
                {
                    float radius = i%7 == 0 ? 1.8f : 1;
                    starlight.Color = Color.FromArgb(stars.Next(70,240),Color.LightCyan);
                    g.FillEllipse(starlight, stars.Next(158,464),stars.Next(3,66),radius,radius);
                }
            }
            var glow = Rgb(Tone(0xFFFDE1,0x88F6FF,0xFFEE9C));
            using (var halo = new GraphicsPath())
            {
                halo.AddEllipse(244,-35,198,160);
                using (var brush = new PathGradientBrush(halo))
                {
                    brush.CenterColor = Color.FromArgb(195,glow);
                    brush.SurroundColors = new[] {Color.FromArgb(0,glow)};
                    brush.SetSigmaBellShape(1f);
                    g.FillPath(brush,halo);
                }
            }
            if (mode == Scene.Idle || mode == Scene.Active)
            {
                float aspect = (Width/464f)/(Height/138f);
                float ry = Math.Min(18,20*aspect), rx = ry/aspect;
                using (var sun = new SolidBrush(Rgb(mode == Scene.Active ? 0xE9FFF9 : 0xFFFCE6)))
                    g.FillEllipse(sun,343-rx,36-ry,2*rx,2*ry);
            }
            DrawRanges(g);
            DrawLake(g);
            var rng = new Random(315);
            Ridge(g, rng, Tone(0x267674,0x11314D,0x723943), Tone(0x66A29B,0x246878,0xCA7B55), 109, 9, 351,109,369,102,389,96,402,87,427,78,447,72,465,65);
            Ridge(g, rng, Tone(0x367B7B,0x173A59,0xA65637), Tone(0x64A19C,0x36838D,0xEF9F58), 114, 8, 105,64,172,71,227,96,263,105,282,114);
            Ridge(g, rng, Tone(0x14565C,0x081E33,0x63303A), Tone(0x296D6D,0x123C50,0x8F4F49), 140, 16, 317,143,354,130,377,124,401,118,436,102,465,94);
            using (var trees = new SolidBrush(Rgb(Tone(0x154F54,0x071D32,0x512938))))
            {
                Pine(g, rng, trees, 404, 122, 45);
                Pine(g, rng, trees, 426, 121, 70);
                Pine(g, rng, trees, 445, 117, 49);
                Pine(g, rng, trees, 459, 113, 83);
                Ridge(g, rng, Tone(0x154F54,0x071D32,0x512938), Tone(0x12454B,0x061727,0x452537), 140, 15, 350,140,397,132,422,119,465,104);
            }
            Color shade = Rgb(Tone(0xEAF8F6,0x0B273D,0xFFF4DC));
            using (var veil = new LinearGradientBrush(new Rectangle(-1,0,338,138), shade, Color.Transparent, 0f))
            {
                veil.InterpolationColors = new ColorBlend {
                    Colors = new Color[] { shade, shade, Color.FromArgb(213,shade), Color.FromArgb(0,shade) },
                    Positions = new float[] {0f, .31f, .57f, 1f}
                };
                g.FillRectangle(veil, 0, 0, 336, 138);
            }
            if (mode == Scene.Idle)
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
