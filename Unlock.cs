using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UUPrivacy
{
    internal static class WindowsAccount
    {
        [DllImport("secur32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool GetUserNameExW(int format, StringBuilder name, ref uint size);
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int NetUserGetInfo(string server, string user, int level, out IntPtr info);
        [DllImport("netapi32.dll")]
        static extern int NetApiBufferFree(IntPtr buffer);
        [StructLayout(LayoutKind.Sequential)]
        struct UserInfo10 { public IntPtr Name, Comment, UserComment, FullName; }

        internal static string DisplayName()
        {
            string login = Environment.UserName;
            if (String.Equals(Environment.UserDomainName, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            {
                IntPtr info;
                if (NetUserGetInfo(null, login, 10, out info) != 0) return login;
                try
                {
                    var account = (UserInfo10)Marshal.PtrToStructure(info, typeof(UserInfo10));
                    var full = Marshal.PtrToStringUni(account.FullName);
                    return String.IsNullOrWhiteSpace(full) ? login : full.Trim();
                }
                finally { NetApiBufferFree(info); }
            }
            const int nameDisplay = 3;
            uint size = 0;
            GetUserNameExW(nameDisplay, null, ref size);
            if (size == 0 || size > 32768) return login;
            var buffer = new StringBuilder((int)size);
            if (!GetUserNameExW(nameDisplay, buffer, ref size)) return login;
            string display = buffer.ToString().Trim();
            return display.Length == 0 ? login : display;
        }
    }

    internal static class AppPassword
    {
        const string SettingsKey = @"Software\UUPrivacy";
        internal static bool IsConfigured { get { return ReadVerifier() != null; } }
        static string[] ReadVerifier()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
            {
                string raw = key == null ? null : key.GetValue("PasswordVerifier") as string;
                if (String.IsNullOrEmpty(raw)) return null;
                var parts = raw.Split(':');
                if (parts.Length != 2) return null;
                try
                {
                    if (Convert.FromBase64String(parts[0]).Length != 16 ||
                        Convert.FromBase64String(parts[1]).Length != 32) return null;
                }
                catch (FormatException) { return null; }
                return parts;
            }
        }
        internal static void Set(string value)
        {
            if (String.IsNullOrEmpty(value)) throw new ArgumentException("请输入防窥应用密码。");
            byte[] salt = new byte[16], hash;
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(salt);
            using (var kdf = new Rfc2898DeriveBytes(value, salt, 210000, HashAlgorithmName.SHA256))
                hash = kdf.GetBytes(32);
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey))
                    key.SetValue("PasswordVerifier", Convert.ToBase64String(salt) + ":" +
                        Convert.ToBase64String(hash), RegistryValueKind.String);
            }
            finally { Array.Clear(hash, 0, hash.Length); }
        }
        internal static bool Matches(string value)
        {
            if (String.IsNullOrEmpty(value)) return false;
            var parts = ReadVerifier();
            if (parts == null) return false;
            byte[] salt = Convert.FromBase64String(parts[0]), expected = Convert.FromBase64String(parts[1]);
            using (var kdf = new Rfc2898DeriveBytes(value, salt, 210000, HashAlgorithmName.SHA256))
            {
                var actual = kdf.GetBytes(expected.Length);
                int diff = 0;
                for (int i = 0; i < actual.Length; i++) diff |= actual[i] ^ expected[i];
                Array.Clear(actual, 0, actual.Length);
                return diff == 0;
            }
        }
    }

    sealed class SetupPasswordWindow : Form
    {
        readonly TextBox entry = new TextBox(), confirmation = new TextBox();
        readonly Label feedback = new Label();
        readonly Button save = new Button();
        bool saving;
        internal SetupPasswordWindow(Icon icon)
        {
            Text = "设置防窥应用密码"; Icon = icon;
            Font = new Font("Microsoft YaHei UI", 10f);
            ClientSize = new Size(380, 294); AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            BackColor = Surface.Paper; ForeColor = Surface.Ink;
            feedback.ForeColor = Color.FromArgb(169, 57, 37);
            entry.AccessibleName = "防窥应用密码"; confirmation.AccessibleName = "确认防窥应用密码";
            var description = new Label { Text = "首次使用，请设置本应用的独立解锁密码。", AutoSize = true, Left = 20, Top = 18 };
            var first = new Label { Text = "密码", AutoSize = true, Left = 20, Top = 58 };
            var second = new Label { Text = "再次输入", AutoSize = true, Left = 20, Top = 123 };
            entry.SetBounds(20, 83, 340, 28); confirmation.SetBounds(20, 148, 340, 28);
            entry.UseSystemPasswordChar = confirmation.UseSystemPasswordChar = true;
            entry.MaxLength = confirmation.MaxLength = 128;
            feedback.SetBounds(20, 186, 340, 36);
            save.Text = "保存密码"; save.SetBounds(250, 238, 110, 38);
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(130, 238, 108, 38);
            Surface.Style(save, true); Surface.Style(cancel, false);
            description.ForeColor = Surface.Teal;
            save.Click += delegate { Save(); };
            Controls.AddRange(new Control[] { description, first, entry, second, confirmation, feedback, save, cancel });
            AcceptButton = save; CancelButton = cancel;
            Shown += delegate { entry.Focus(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (saving) e.Cancel = true;
            };
            FormClosed += delegate { entry.Clear(); confirmation.Clear(); };
        }
        async void Save()
        {
            if (saving) return;
            if (entry.Text.Length == 0) { feedback.Text = "请输入密码。"; return; }
            if (entry.Text != confirmation.Text) { feedback.Text = "两次输入不一致。"; return; }
            saving = true; save.Enabled = false;
            string value = entry.Text;
            entry.Clear(); confirmation.Clear();
            try
            {
                await System.Threading.Tasks.Task.Run(() => AppPassword.Set(value));
                value = null;
                if (Disposing || IsDisposed) return;
                saving = false; DialogResult = DialogResult.OK;
            }
            catch (Exception)
            {
                saving = false; save.Enabled = true;
                feedback.Text = "密码保存失败，请重试。";
            }
            finally { value = null; }
        }
    }

    sealed class PasswordWindow : Form
    {
        // Paint a readable cue on the native masked edit, including in print previews.
        sealed class PasswordEntry : TextBox
        {
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg != 0x000F && m.Msg != 0x0317 && m.Msg != 0x0318) return;
                if (TextLength != 0 || !IsHandleCreated) return;
                using (var g = m.Msg == 0x000F || m.WParam == IntPtr.Zero ?
                    CreateGraphics() : Graphics.FromHdc(m.WParam))
                {
                    var area = ClientRectangle;
                    area.X += 2; area.Width = Math.Max(0, area.Width - 2);
                    TextRenderer.DrawText(g, "密码", Font, area, Color.FromArgb(199, 208, 218),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                        TextFormatFlags.SingleLine);
                }
            }
            protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        }
        readonly TextBox entry = new PasswordEntry();
        readonly Label feedback = new Label(), title = new Label();
        sealed class SubmitButton : Button
        {
            public override void NotifyDefault(bool value) { base.NotifyDefault(false); }
        }
        readonly Button submit = new SubmitButton(), back = new Button();
        readonly LinkLabel forgot = new LinkLabel();
        readonly Action unlock;
        readonly Bitmap backdrop;
        readonly Font nameFont = new Font("Microsoft YaHei UI", 23, FontStyle.Regular);
        readonly Font arrowFont = new Font("Segoe UI Symbol", 16);
        static readonly Color FieldColor = Color.FromArgb(39, 44, 50);
        Rectangle avatar, field;
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        readonly Func<IntPtr, bool> foreground;
        bool checking, ready, accepting, cancelled;

        bool OwnsInput()
        {
            return !cancelled && !Disposing && !IsDisposed && Visible && IsHandleCreated &&
                foreground(Handle) && ContainsFocus;
        }
        void CancelInput()
        {
            if (cancelled || IsDisposed || Disposing) return;
            cancelled = true;
            accepting = false;
            idle.Stop();
            entry.ReadOnly = true;
            entry.Clear();
            entry.Visible = false;
            submit.Visible = false;
            Invalidate();
            // Let the activation change finish before disposing the form.
            if (IsHandleCreated) BeginInvoke(new Action(delegate { if (!IsDisposed && !Disposing) Close(); }));
        }
        float scale = 1f;

        const int IdleTimeoutMs = 15000;
        readonly Timer idle = new Timer { Interval = IdleTimeoutMs };

        void RestartIdle()
        {
            if (!accepting || !ready || !Visible || Disposing || IsDisposed) return;
            idle.Stop();
            idle.Start();
        }

        internal PasswordWindow(Icon icon, Bitmap background, Rectangle display, Action onSuccess,
            Func<IntPtr, bool> foregroundCheck = null)
        {
            foreground = foregroundCheck ?? (h => GetForegroundWindow() == h);
            unlock = onSuccess; Icon = icon; backdrop = background;

            Text = "防窥解锁"; Font = new Font("Microsoft YaHei UI", 10.5f);
            FormBorderStyle = FormBorderStyle.None; MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true; Bounds = display;
            BackColor = Color.FromArgb(24, 34, 47); ForeColor = Color.White;

            title.Text = Environment.UserName; title.Font = nameFont;
            title.UseMnemonic = false; title.AutoEllipsis = true;
            title.TextAlign = feedback.TextAlign = ContentAlignment.MiddleCenter;
            title.BackColor = feedback.BackColor = Color.Transparent;

            entry.UseSystemPasswordChar = true; entry.BorderStyle = BorderStyle.None;
            entry.BackColor = FieldColor; entry.ForeColor = Color.White;
            entry.MaxLength = 128; entry.ShortcutsEnabled = false; entry.AccessibleName = "密码";
            entry.TabIndex = 0;
            entry.Enter += delegate { Invalidate(field); };
            entry.Leave += delegate { Invalidate(field); };

            StyleButton(submit, "→", "提交防窥应用密码", Color.FromArgb(48, 72, 91), arrowFont); submit.TabIndex = 1;
            submit.Click += delegate { Check(); };
            StyleButton(back, "←", "返回锁屏", Color.Transparent, arrowFont); back.TabIndex = 3;
            back.Click += delegate { Close(); };
            forgot.Text = "忘记密码"; forgot.TabIndex = 2; forgot.TextAlign = ContentAlignment.MiddleCenter;
            forgot.BackColor = Color.Transparent; forgot.LinkColor = forgot.VisitedLinkColor = Color.White;
            forgot.ActiveLinkColor = Color.LightCyan; forgot.LinkBehavior = LinkBehavior.HoverUnderline;
            forgot.LinkClicked += delegate { feedback.Text = "在手机里点击操作进入桌面"; };

            Controls.AddRange(new Control[] { title, entry, feedback, forgot, back, submit });
            // Never advertise an input field before foreground activation succeeds.
            entry.Visible = submit.Visible = false;
            entry.ReadOnly = true;
            Deactivate += delegate { CancelInput(); };
            KeyPreview = true;
            idle.Tick += delegate { idle.Stop(); Close(); };
            KeyDown += delegate { RestartIdle(); };
            entry.TextChanged += delegate { RestartIdle(); };
            MouseDown += delegate { RestartIdle(); };
            foreach (Control control in Controls)
                control.MouseDown += delegate { RestartIdle(); };
            ready = true; Arrange();
            Shown += async delegate {
                if (Disposing || IsDisposed) return;
                Arrange(); Activate();
                if (cancelled || !foreground(Handle)) { CancelInput(); return; }
                entry.Visible = true;
                if (!entry.Focus() || !entry.Focused || !OwnsInput()) { CancelInput(); return; }
                entry.Clear();
                entry.ReadOnly = false;
                accepting = true;
                submit.Visible = true;
                AcceptButton = submit;
                Invalidate(); RestartIdle();
                string name = await System.Threading.Tasks.Task.Run(() => WindowsAccount.DisplayName());
                if (!Disposing && !IsDisposed) title.Text = name;
            };
            FormClosed += delegate { accepting = ready = false; cancelled = true; idle.Stop(); entry.Clear(); };
        }
        void StyleButton(Button button, string text, string label, Color fill, Font font)
        {
            button.Text = text; button.AccessibleName = label; button.Font = font;
            button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0;
            button.UseVisualStyleBackColor = false; button.BackColor = fill; button.ForeColor = Color.White;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(68, 76, 86);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(49, 57, 66);
            button.Cursor = Cursors.Hand;
        }
        int Px(int logical) { return (int)Math.Round(logical * scale); }
        void Arrange()
        {
            if (!ready || ClientSize.Width < 2 || ClientSize.Height < 2) return;
            scale = Math.Min(DeviceDpi / 96f, Math.Min(ClientSize.Width / 370f, ClientSize.Height / 405f));
            int cx = ClientSize.Width / 2;
            int y = Math.Max(Px(36), (int)(ClientSize.Height * .47) - Px(149));
            avatar = new Rectangle(cx - Px(68), y, Px(136), Px(136));
            int titleWidth = Math.Min(Px(530), ClientSize.Width - Px(32));
            title.SetBounds(cx - titleWidth / 2, y + Px(148), titleWidth, Px(46));
            field = new Rectangle(cx - Px(150), title.Bottom + Px(12), Px(300), Px(42));
            submit.SetBounds(field.Right - Px(42), field.Top + Px(2), Px(39), field.Height - Px(5));
            entry.SetBounds(field.Left + Px(12), field.Top + (field.Height - entry.PreferredHeight) / 2,
                submit.Left - field.Left - Px(20), entry.PreferredHeight);
            forgot.SetBounds(cx - Px(100), field.Bottom + Px(12), Px(200), Px(30));
            feedback.SetBounds(cx - Px(175), forgot.Bottom + Px(2), Px(350), Px(34));
            back.SetBounds(Px(22), Px(22), Px(42), Px(38));

            // Only the form's visible controls intercept the shared pointer. The
            // existing per-monitor cover paints the same backdrop everywhere else.
            using (var medallion = new System.Drawing.Drawing2D.GraphicsPath())
            {
                var outline = Rectangle.Inflate(avatar, Px(3), Px(3));
                medallion.AddEllipse(outline);
                var region = new Region(medallion);
                region.Union(title.Bounds); region.Union(field); region.Union(forgot.Bounds);
                region.Union(feedback.Bounds); region.Union(back.Bounds);
                Region = region;
            }
            Invalidate();
        }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Arrange(); }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); Arrange(); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (backdrop != null && ClientSize.Width > 1 && ClientSize.Height > 1)
                PrivacyScreen.PaintSignInBackdrop(e.Graphics, ClientRectangle, backdrop);
            else base.OnPaintBackground(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!ready) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(avatar,
                Color.FromArgb(68, 224, 238, 255), Color.FromArgb(30, 207, 228, 248), 55f))
            using (var rim = new Pen(Color.FromArgb(78, Color.White), Math.Max(1, scale)))
            {
                g.FillEllipse(fill, avatar); g.DrawEllipse(rim, avatar);
            }
            using (var stroke = new Pen(Color.FromArgb(230, Color.White), Math.Max(2, Px(4))))
            {
                stroke.StartCap = stroke.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                int cx = avatar.Left + avatar.Width / 2, top = avatar.Top;
                g.DrawEllipse(stroke, cx - Px(17), top + Px(31), Px(34), Px(34));
                g.DrawBezier(stroke, cx - Px(37), top + Px(100), cx - Px(37), top + Px(62),
                    cx + Px(37), top + Px(62), cx + Px(37), top + Px(100));
            }
            if (!accepting) return;
            int radius = Math.Max(2, Px(5)), d = 2 * radius;
            using (var shape = new System.Drawing.Drawing2D.GraphicsPath())
            using (var solid = new SolidBrush(FieldColor))
            using (var border = new Pen(Color.FromArgb(138, 153, 166)))
            using (var line = new Pen(entry.Focused ? Color.FromArgb(126, 209, 248) : Color.FromArgb(153, 166, 179),
                Math.Max(1, Px(2))))
            {
                shape.AddArc(field.Left+1, field.Top+1, d, d, 180, 90);
                shape.AddArc(field.Right-d-1, field.Top+1, d, d, 270, 90);
                shape.AddArc(field.Right-d-1, field.Bottom-d-1, d, d, 0, 90);
                shape.AddArc(field.Left+1, field.Bottom-d-1, d, d, 90, 90);
                shape.CloseFigure(); g.FillPath(solid, shape); g.DrawPath(border, shape);
                g.DrawLine(line, field.Left+radius, field.Bottom-2, field.Right-radius, field.Bottom-2);
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { ready = false; idle.Dispose(); nameFont.Dispose(); arrowFont.Dispose(); }
            base.Dispose(disposing);
        }
        protected override bool ProcessCmdKey(ref Message message, Keys key)
        {
            if (key == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref message, key);
        }
        async void Check()
        {
            if (!accepting || checking) return;
            if (!OwnsInput()) { CancelInput(); return; }
            if (entry.TextLength == 0) { entry.Focus(); return; }
            RestartIdle();
            checking = true; submit.Enabled = false;
            string value = entry.Text; entry.Clear();
            bool ok = await System.Threading.Tasks.Task.Run(() => AppPassword.Matches(value));
            value = null;
            if (IsDisposed || Disposing) return;
            if (!accepting || !OwnsInput()) { CancelInput(); return; }
            if (ok) { unlock(); return; }
            feedback.Text = "密码不正确，请重新输入。";
            submit.Enabled = true; checking = false; entry.Focus();
        }
    }

    sealed class PhoneConfirmation : Form
    {
        readonly Label request = new Label();
        readonly Label progress = new Label();
        string digits; int position;
        readonly Action confirmed;
        internal PhoneConfirmation(Icon icon, Action onConfirmed)
        {
            confirmed = onConfirmed; Text = "手机退出防窥"; Icon = icon;
            Font = new Font("Microsoft YaHei UI", 11);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.Manual; ClientSize = new Size(320, 274);
            BackColor = Surface.Paper; ForeColor = Surface.Ink;
            request.SetBounds(16, 12, 288, 34); progress.SetBounds(16, 47, 288, 30);
            request.Font = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
            request.ForeColor = Surface.Teal;
            progress.ForeColor = Surface.Slate;
            request.TextAlign = progress.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(request); Controls.Add(progress);
            for (int i = 0; i < 10; i++)
            {
                int n = (i + 1) % 10;
                var b = new Button { Text = n.ToString(), TabStop = false };
                b.SetBounds(16 + (i == 9 ? 1 : i % 3) * 98, 84 + i / 3 * 46, 90, 40);
                Surface.Style(b, false);
                b.Click += delegate { SelectDigit(n); };
                Controls.Add(b);
            }
            ResetCode(false);
        }
        void ResetCode(bool wrong)
        {
            using (var rng = RandomNumberGenerator.Create())
            {
                var bytes = new byte[4]; rng.GetBytes(bytes);
                digits = String.Concat(Array.ConvertAll(bytes, b => (b % 10).ToString()));
            }
            position = 0;
            request.Text = "依次点按　" + String.Join("  ", digits.ToCharArray());
            progress.Text = wrong ? "顺序有误，请按新数字点选。" : "点完四位数字后进入桌面。";
        }
        internal void SelectDigit(int n)
        {
            if (digits[position] - '0' != n) { ResetCode(true); return; }
            position++;
            if (position == digits.Length) { position = 0; confirmed(); return; }
            progress.Text = new String('●', position) + new String('○', digits.Length - position);
        }
    }
}
