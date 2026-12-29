using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UUPrivacy
{
    static class Program
    {
        [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [MTAThread]
        static int Main(string[] args)
        {
            bool preview = args.Contains("--preview");
            if (args.Contains("--watch-worker")) return new Recovery().Supervise(true, true);
            if (!args.Contains("--tray-worker"))
            {
                if (!preview) return new Recovery().Supervise(args.Contains("--tray"));
                var info = new ProcessStartInfo(Application.ExecutablePath,
                    "--tray-worker --preview" + (args.Contains("--tray") ? " --tray" : ""))
                    { UseShellExecute = false };
                return StreamCursor.RunWorker(info);
            }
            int result = 1;
            var ui = new Thread(delegate() { result = RunTray(args, preview); });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ui.Join();
            return result;
        }

        static int RunTray(string[] args, bool preview)
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\UUPrivacy.ShowPanel.v1", out first))
            {
                if (!first) { if (!args.Contains("--tray")) wake.Set(); return 0; }
                using (var app = new TrayApp(wake, args.Contains("--tray"), args.Contains("--preview")))
                {
                    if (!preview) GuardLease.StartMonitor();
                    Recovery.Log("started");
                    Application.Run(app);
                    string reason = Recovery.ShuttingDown ? "session_end" : app.ExitReason;
                    Recovery.Log("exited reason=" + reason);
                    return !preview && (reason == "unexpected" || reason == "panel_lost") ? 70 : 0;
                }
            }
        }
    }


    static class Surface
    {
        internal static readonly Color Ink = Color.FromArgb(24, 45, 65);
        internal static readonly Color Slate = Color.FromArgb(79, 101, 119);
        internal static readonly Color Teal = Color.FromArgb(0, 116, 106);
        internal static readonly Color Paper = Color.FromArgb(243, 247, 249);

        internal static void Style(Button b, bool primary)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.ForeColor = primary ? Color.White : Ink;
            b.BackColor = primary ? Teal : Color.White;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(205, 219, 228);
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 96, 88) : Color.FromArgb(227, 244, 241);
            b.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(0, 81, 76) : Color.FromArgb(207, 232, 229);
        }

        internal static void BuildPanel(Form panel, Label status, Label connection, Button toggle, Button preview,
            Label wallpaperStatus, Button chooseWallpaper, Button followDesktop, CheckBox login, Label hint,
            Button wakeScreen, CheckBox hidePointer)
        {
            panel.SuspendLayout();
            panel.AutoScaleDimensions = new SizeF(96, 96);
            panel.AutoScaleMode = AutoScaleMode.Dpi;
            panel.Font = new Font("Microsoft YaHei UI", 10f);
            panel.BackColor = Paper; panel.ForeColor = Ink;
            panel.ClientSize = new Size(454, 426);
            var banner = new Panel { BackColor = Color.FromArgb(16, 46, 65) };
            banner.SetBounds(0, 0, 454, 124);
            banner.Paint += delegate(object sender, PaintEventArgs e) {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(banner.ClientRectangle,
                    banner.BackColor, Color.FromArgb(23, 84, 93), 15f))
                    g.FillRectangle(fill, banner.ClientRectangle);
                var saved = g.Save();
                g.ScaleTransform(banner.Width / 454f, banner.Height / 124f);
                using (var lines = new Pen(Color.FromArgb(42, 129, 235, 211), 1))
                using (var border = new Pen(Color.FromArgb(146, 235, 212), 2.6f))
                using (var glass = new SolidBrush(Color.FromArgb(36, 100, 233, 206)))
                {
                    for (int r = 43; r <= 105; r += 15) g.DrawEllipse(lines, 380-r, 62-r, 2*r, 2*r);
                    var shape = new Point[] {new Point(380,30),new Point(407,41),new Point(404,70),
                        new Point(396,82),new Point(380,94),new Point(364,82),new Point(356,70),new Point(353,41)};
                    g.FillPolygon(glass, shape); g.DrawPolygon(border, shape);
                    g.DrawArc(border, 374, 48, 12, 16, 180, 180);
                    g.FillRectangle(border.Brush, 370, 56, 20, 15);
                }
                g.Restore(saved);
            };
            var brand = new Label { Text = "UU   /   远程防窥", ForeColor = Color.FromArgb(154, 236, 216),
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
            brand.SetBounds(23, 16, 268, 22);
            status.SetBounds(20, 39, 292, 43);
            status.ForeColor = Color.White; status.Font = new Font("Microsoft YaHei UI", 18f, FontStyle.Bold);
            connection.SetBounds(23, 85, 310, 26); connection.ForeColor = Color.FromArgb(211, 229, 237);
            brand.BackColor = status.BackColor = connection.BackColor = Color.Transparent;
            banner.Controls.AddRange(new Control[] {brand, status, connection});
            toggle.SetBounds(24, 145, 154, 44);
            preview.SetBounds(188, 145, 116, 44); preview.Text = "预览 15 秒";
            wakeScreen.SetBounds(314, 145, 116, 44); wakeScreen.Text = "串流唤醒";
            wakeScreen.AccessibleDescription = "在本机实体屏显示密码框，仍需输入防窥密码。";
            wallpaperStatus.SetBounds(22, 212, 410, 26);
            wallpaperStatus.AutoEllipsis = true; wallpaperStatus.UseMnemonic = false;
            chooseWallpaper.SetBounds(24, 243, 197, 36); chooseWallpaper.Text = "选择锁屏壁纸…";
            followDesktop.SetBounds(233, 243, 197, 36); followDesktop.Text = "跟随桌面壁纸";
            login.SetBounds(24, 294, 228, 30); login.Text = "登录 Windows 后在托盘运行";
            hidePointer.SetBounds(255, 294, 175, 30); hidePointer.Text = "串流时隐藏鼠标";
            hidePointer.AccessibleDescription = "如果手机上的光标也消失，请取消勾选。";
            hint.SetBounds(24, 340, 406, 67);
            hint.Padding = new Padding(12, 10, 8, 6);
            hint.BackColor = Color.FromArgb(226, 238, 241); hint.ForeColor = Slate;
            hint.Font = new Font("Microsoft YaHei UI", 9f);
            Style(toggle, true); Style(preview, false); Style(wakeScreen, false);
            Style(chooseWallpaper, false); Style(followDesktop, false);
            panel.Controls.AddRange(new Control[] {banner, toggle, preview, wakeScreen, chooseWallpaper, followDesktop,
                wallpaperStatus, login, hidePointer, hint});
            panel.ResumeLayout(true);
        }
    }

    sealed class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "UUPrivacyReminder";
        const string PreferencesKey = @"Software\UUPrivacy";
        readonly Form panel = new Form();
        readonly Label status = new Label(), hint = new Label(), connection = new Label();
        readonly Button toggle = new Button();
        readonly Button preview = new Button(), wakeScreen = new Button();
        readonly CheckBox hidePointer = new CheckBox { Checked = true };
        readonly StreamCursor streamCursor = StreamCursor.ForWorker();
        bool localCursorHidden, cursorUnavailable, dropping;
        readonly Button chooseWallpaper = new Button(), followDesktop = new Button();
        readonly Label wallpaperStatus = new Label();
        string wallpaperPath;
        readonly CheckBox login = new CheckBox();
        NotifyIcon tray;
        readonly Recovery recovery = new Recovery();
        internal string ExitReason = "unexpected";
        long nextTrayCheck;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly HostProbe probe = new HostProbe();
        readonly Reminder reminder = new Reminder();
        readonly Stopwatch elapsed = Stopwatch.StartNew();
        readonly EventWaitHandle wake;
        List<PrivacyScreen> screens = new List<PrivacyScreen>();
        List<PrivacyScreen> corners = new List<PrivacyScreen>();
        PasswordWindow password;
        CoverOrder coverOrder;
        PhoneConfirmation phone;
        readonly Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        bool streaming;
        Link lastLink = Link.Unknown;
        int missingStream;
        Image wallpaper;
        Form prompt;
        bool probing, quitting, previewOnly, startupPreview, configuringPassword;
        long nextProbe, previewUntil;
        string geometry = "", lastState = "正在检查 UU 远程连接";
        bool Covered { get { return screens.Count > 0; } }

        internal TrayApp(EventWaitHandle command, bool hidden, bool timedPreview)
        {
            wake = command;
            previewOnly = startupPreview = timedPreview;
            panel.Text = "UU 远程防窥"; panel.Icon = appIcon;
            Surface.BuildPanel(panel, status, connection, toggle, preview, wallpaperStatus,
                chooseWallpaper, followDesktop, login, hint, wakeScreen, hidePointer);
            panel.StartPosition = FormStartPosition.CenterScreen;
            panel.FormBorderStyle = FormBorderStyle.FixedDialog;
            panel.MaximizeBox = false;
            panel.FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (e.CloseReason == CloseReason.WindowsShutDown) ExitReason = "session_end";
                if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; panel.Hide(); }
            };
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PreferencesKey))
                {
                    wallpaperPath = key == null ? null : key.GetValue("WallpaperPath") as string;
                    if (key != null) hidePointer.Checked = !Object.Equals(key.GetValue("HideStreamCursor"), 0);
                }
            }
            catch { wallpaperPath = null; }
            var handle = panel.Handle;
            toggle.Click += delegate { if (Covered) RequestExit(); else Switch(true, false); };
            preview.Click += delegate { Switch(true, true); };
            BindWakeClick(wakeScreen, RequestPassword);
            hidePointer.Click += delegate {
                try
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(PreferencesKey))
                        key.SetValue("HideStreamCursor", hidePointer.Checked ? 1 : 0, RegistryValueKind.DWord);
                }
                catch (Exception) { Error("本次选择仅对当前运行生效，无法保存设置。"); }
                SyncPointer();
                RefreshPanel();
            };
            chooseWallpaper.Click += delegate { ChooseWallpaper(); };
            followDesktop.Click += delegate { SaveWallpaper(null); };
            login.Checked = LoginEnabled();
            login.Click += delegate {
                try
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (login.Checked) key.SetValue(RunName, StartupCommand());
                        else key.DeleteValue(RunName, false);
                    }
                }
                catch (Exception ex) { login.Checked = LoginEnabled(); Error(ex.Message); }
            };
            menu.Items.Add("打开控制面板", null, delegate { ShowPanel(); });
            var unlockItem = menu.Items.Add("本机密码解锁…", null, delegate { RequestPassword(); });
            menu.Opening += delegate { unlockItem.Enabled = Covered && phone == null && !dropping; };
            var action = menu.Items.Add("开启防窥", null, delegate { if (Covered) ShowPanel(); else Switch(true, false); });
            menu.Opening += delegate { action.Text = Covered ? "打开解锁面板" : "开启防窥"; };
            menu.Items.Add("退出应用", null, delegate { if (Covered) RequestPassword(); else { ExitReason = "user_exit"; ExitThread(); } });
            if (timedPreview) ExitReason = "preview";
            InstallTray();
            RefreshPanel();
            if (!hidden || timedPreview) ShowPanel();
            clock.Tick += delegate { Tick(); };
            clock.Start();
        }

        void InstallTray()
        {
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            tray = new NotifyIcon { Icon = appIcon, Text = "UU 远程防窥", ContextMenuStrip = menu };
            tray.DoubleClick += delegate { ShowPanel(); };
            tray.Visible = true;
        }

        void CheckTray(long ms)
        {
            if (ms < nextTrayCheck || Recovery.ShuttingDown) return;
            nextTrayCheck = ms + 15000;
            if (!recovery.NeedsRepair(Recovery.Present(tray))) return;
            InstallTray();
            Recovery.Log("tray_rebuilt");
        }

        static string StartupCommand() { return "\"" + Application.ExecutablePath + "\" --tray"; }
        bool LoginEnabled()
        {
            try { using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && String.Equals(key.GetValue(RunName) as string, StartupCommand(), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
        void ShowPanel()
        {
            panel.Show(); panel.WindowState = FormWindowState.Normal;
            if (!Covered || streaming) panel.Activate();
            else RequestPassword();
        }
        void Error(string message) { MessageBox.Show(panel, message, "UU 远程防窥", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        void SaveWallpaper(string path)
        {
            if (Covered) return;
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(PreferencesKey))
                {
                    if (String.IsNullOrEmpty(path)) key.DeleteValue("WallpaperPath", false);
                    else key.SetValue("WallpaperPath", path, RegistryValueKind.String);
                }
                wallpaperPath = path;
                RefreshPanel();
            }
            catch (Exception ex) { Error("壁纸设置保存失败。\r\n" + ex.Message); }
        }
        void ChooseWallpaper()
        {
            if (Covered) return;
            using (var dialog = new OpenFileDialog {
                Title = "选择锁屏壁纸", CheckFileExists = true, Multiselect = false,
                Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp|所有文件|*.*"
            })
            {
                if (dialog.ShowDialog(panel) != DialogResult.OK) return;
                try { using (var test = PrivacyScreen.LoadPicture(dialog.FileName)) { } }
                catch (Exception) { Error("这张图片无法读取，请选择其他 JPG、PNG 或 BMP 图片。"); return; }
                SaveWallpaper(dialog.FileName);
            }
        }
        Image LoadSelectedWallpaper()
        {
            if (!String.IsNullOrEmpty(wallpaperPath))
            {
                try { return PrivacyScreen.LoadPicture(wallpaperPath); }
                catch (Exception) { Error("自选壁纸暂时无法读取，本次使用桌面壁纸。\r\n请检查图片是否被移动或删除。"); }
            }
            return PrivacyScreen.LoadWallpaper();
        }
        internal static void BindWakeClick(Button button, Action request)
        {
            // Never turn ordinary remote typing on a focused button into a wake request.
            button.MouseClick += delegate(object sender, MouseEventArgs e) {
                if (button.Enabled && e.Button == MouseButtons.Left) request();
            };
        }
        internal static bool CanWake(bool covered, bool connected, bool entering, bool confirming)
        {
            return covered && connected && !entering && !confirming;
        }
        internal static bool LocalKeys(Link link, bool remote)
        {
            return !remote && link == Link.Offline;
        }
        // Recheck at key release: a UU session may have started between polls.
        void RequestFromCover()
        {
            if (!Covered || dropping || quitting || password != null || phone != null ||
                !LocalKeys(lastLink, streaming)) return;
            var current = probe.Read();
            if (current != Link.Offline) { UpdateInputMode(current); return; }
            if (screens.Any(s => s.ContainsFocus)) RequestPassword();
        }
        internal static bool HidePointer(bool covered, bool dropping, bool quitting)
        {
            return covered && !dropping && !quitting;
        }
        void SyncPointer()
        {
            bool masked = HidePointer(Covered, dropping, quitting);
            bool local = masked && !streaming;
            if (localCursorHidden && !local) { Cursor.Show(); localCursorHidden = false; }
            cursorUnavailable = !streamCursor.SetHidden(masked && streaming && hidePointer.Checked);
            if (local && !localCursorHidden) { Cursor.Hide(); localCursorHidden = true; }
        }

        void RefreshPanel()
        {
            bool previewing = Covered && previewUntil > 0;
            status.Text = previewing ? "防窥预览  " + Reminder.Remaining(previewUntil, elapsed.ElapsedMilliseconds) + " 秒"
                : Covered ? "防窥已开启" : "防窥已关闭";
            connection.Text = lastState;
            toggle.Text = previewing ? "结束预览" : Covered ? "退出防窥模式" : "开启防窥";
            preview.Enabled = !Covered;
            wakeScreen.Enabled = CanWake(Covered, streaming, password != null, phone != null);
            chooseWallpaper.Enabled = !Covered;
            followDesktop.Enabled = !Covered && !String.IsNullOrEmpty(wallpaperPath);
            wallpaperStatus.Text = String.IsNullOrEmpty(wallpaperPath) ? "壁纸　跟随桌面壁纸" :
                "壁纸　" + Path.GetFileName(wallpaperPath);
            hint.Text = cursorUnavailable ? "系统光标切换未成功，请取消勾选后重试。\r\n手机可点「退出防窥模式」。"
                : password != null ? "请等实体屏出现输入框后再输入密码。\r\n按 Esc 或闲置 15 秒返回防窥画面。"
                : Covered && streaming ? "点「串流唤醒」在电脑上输入密码。\r\n手机端可点「退出防窥模式」完成确认。"
                : Covered && lastLink == Link.Unknown ? "连接状态待确认，键盘唤醒已暂停。\r\n请使用右下角小锁或托盘的「本机密码解锁」。"
                : Covered ? "按空格或回车，看到输入框后再输入密码。\r\n按 Esc 或闲置 15 秒返回防窥画面。"
                : "远程约 3 分钟后提醒一次。\r\n连接手机并开启防窥后，可用「串流唤醒」。";
        }
        void RequestPassword()
        {
            if (!Covered || dropping || quitting || phone != null) return;
            if (password != null) { password.Activate(); return; }
            var screen = screens.FirstOrDefault(s => s.ContainsFocus) ??
                screens.FirstOrDefault(s => s.Bounds.Contains(Cursor.Position)) ?? screens[0];
            var background = screen.CreateSignInBackdrop();
            var f = new PasswordWindow(appIcon, background, screen.Bounds, delegate { Switch(false, false); });
            try { PrivacyScreen.Exclude(f.Handle); }
            catch { f.Dispose(); background.Dispose(); return; }
            password = f; screen.SetSignInBackdrop(background);
            SyncPointer(); RefreshPanel();
            f.FormClosed += delegate {
                password = null;
                if (!screen.IsDisposed) screen.SetSignInBackdrop(null);
                background.Dispose();
                if (!dropping && !quitting && Covered)
                {
                    SyncPointer(); RefreshPanel();
                    if (!streaming && !screen.IsDisposed) screen.Activate();
                }
            };
            f.Show();
        }
        void RequestExit()
        {
            if (previewUntil != 0) { Switch(false, false); return; }
            if (!streaming || probe.Read() != Link.Streaming) { RequestPassword(); return; }
            if (phone != null) { phone.Activate(); return; }
            var f = new PhoneConfirmation(appIcon, delegate {
                if (Covered && probe.Read() == Link.Streaming) Switch(false, false);
                else { if (phone != null) phone.Close(); RequestPassword(); }
            });
            var area = Screen.FromControl(panel).WorkingArea;
            f.Location = new Point(area.Left + 20, area.Top + 20);
            if (password != null) password.Close();
            phone = f;
            SyncPointer(); RefreshPanel();
            f.FormClosed += delegate {
                phone = null;
                if (!dropping && !quitting) { SyncPointer(); RefreshPanel(); }
            };
            f.Show(panel); f.Activate();
        }
        void Switch(bool enable, bool timed)
        {
            if (configuringPassword) return;
            if (enable && !AppPassword.IsConfigured)
            {
                configuringPassword = true;
                try
                {
                    using (var setup = new SetupPasswordWindow(appIcon))
                        if (setup.ShowDialog(panel) != DialogResult.OK) return;
                }
                finally { configuringPassword = false; }
            }
            if (!enable)
            {
                DropWindows(); previewUntil = 0; RefreshPanel();
                if (previewOnly) ExitThread();
                return;
            }
            if (Covered) return;
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build;
                    if (key == null || !int.TryParse(key.GetValue("CurrentBuildNumber") as string, out build) || build < 19041)
                        throw new InvalidOperationException("防窥窗口需要 Windows 10 2004 或更新版本。");
                }
                wallpaper = LoadSelectedWallpaper();
                lastLink = probe.Read();
                streaming = lastLink == Link.Streaming; missingStream = 0;
                if (!timed && streaming) PreparePhonePanel();
                Rebuild();
                previewUntil = timed ? elapsed.ElapsedMilliseconds + 15000 : 0;
                // Only a completed full activation counts as a decision. Neither
                // a cancelled setup nor ending a preview consumes the reminder.
                reminder.Activated(timed);
                ClosePrompt();
                RefreshPanel();
            }
            catch (Exception ex) { DropWindows(); previewUntil = 0; RefreshPanel(); Error("防窥未开启。\r\n" + ex.Message); }
        }
        static string Geometry(Screen[] displays)
        {
            return string.Join("|", displays.Select(s => s.DeviceName + s.Bounds.ToString()));
        }
        void PreparePhonePanel()
        {
            var area = Screen.FromControl(panel).WorkingArea;
            panel.StartPosition = FormStartPosition.Manual;
            panel.Location = new Point(area.Left + 20, area.Top + 20);
            panel.Show(); panel.WindowState = FormWindowState.Normal;
        }
        void UpdateInputMode(Link state)
        {
            if (state == Link.Streaming) missingStream = 0;
            else if (missingStream < 2) missingStream++;
            bool allow = state == Link.Streaming || (streaming && missingStream < 2);
            if (allow == streaming && lastLink == state) return;
            bool changed = allow != streaming;
            lastLink = state;
            streaming = allow;
            if (!Covered) return;
            if (password != null) password.Close();
            foreach (var s in screens)
            {
                s.AllowRemoteInput(allow);
                s.EnableKeyboardWake(LocalKeys(state, allow));
            }
            // Keep an explicit local fallback until UU input separation is proven.
            foreach (var c in corners) c.Visible = allow || state == Link.Unknown;
            if (!changed) return;
            SyncPointer();
            if (allow && previewUntil == 0) PreparePhonePanel();
            if (!allow)
            {
                if (phone != null) phone.Close();
                if (password == null && screens.Count > 0) screens[0].Activate();
            }
        }
        void Rebuild()
        {
            var displays = Screen.AllScreens;
            var fresh = new List<PrivacyScreen>();
            var buttons = new List<PrivacyScreen>();
            try
            {
                foreach (var d in displays)
                {
                    var f = new PrivacyScreen(d.Bounds, wallpaper, RequestFromCover, false);
                    f.AllowRemoteInput(streaming);
                    f.EnableKeyboardWake(LocalKeys(lastLink, streaming));
                    fresh.Add(f); f.Prepare();
                    int size = Math.Max(30, Math.Min(48, d.Bounds.Height / 32));
                    var rect = new Rectangle(d.Bounds.Right - size - 8, d.Bounds.Bottom - size - 8, size, size);
                    var c = new PrivacyScreen(rect, null, RequestPassword, true);
                    buttons.Add(c); c.Prepare();
                }
                foreach (var f in fresh) f.Show();
                foreach (var c in buttons) c.Visible = streaming || lastLink == Link.Unknown;
            }
            catch { foreach (var f in fresh.Concat(buttons)) f.Dispose(); throw; }
            dropping = true;
            try { if (password != null) password.Close(); }
            finally { dropping = false; }
            if (coverOrder != null) coverOrder.Dispose();
            foreach (var old in screens) old.Dispose();
            foreach (var old in corners) old.Dispose();
            screens = fresh;
            corners = buttons;
            geometry = Geometry(displays);
            coverOrder = new CoverOrder(screens, corners, delegate { return password; });
            SyncPointer();
            if (!streaming && screens.Count > 0) screens[0].Activate();
        }
        void DropWindows()
        {
            dropping = true;
            SyncPointer();
            if (coverOrder != null) { coverOrder.Dispose(); coverOrder = null; }
            if (password != null) password.Close();
            if (phone != null) phone.Close();
            foreach (var c in corners) c.Dispose();
            corners.Clear();
            foreach (var f in screens) f.Dispose();
            screens.Clear();
            dropping = false;
            if (wallpaper != null) { wallpaper.Dispose(); wallpaper = null; }
        }
        async void Tick()
        {
            if (quitting) return;
            if (cursorUnavailable) SyncPointer();
            if (panel.IsDisposed && !Covered)
            {
                if (ExitReason == "unexpected") ExitReason = "panel_lost";
                ExitThread();
                return;
            }
            CheckTray(elapsed.ElapsedMilliseconds);
            if (wake.WaitOne(0) && !panel.IsDisposed) ShowPanel();
            if (startupPreview) { startupPreview = false; Switch(true, true); if (!Covered) { ExitThread(); return; } }
            long ms = elapsed.ElapsedMilliseconds;
            if (previewUntil > 0 && ms >= previewUntil)
            {
                // A preview is not a decision for the current session.
                DropWindows(); previewUntil = 0; RefreshPanel();
                if (previewOnly) { ExitThread(); return; }
            }
            if (Covered)
            {
                if (previewUntil > 0 && panel.Visible) RefreshPanel();
                if (geometry != Geometry(Screen.AllScreens))
                {
                    try { Rebuild(); }
                    catch (Exception) { lastState = "显示器变化，正在重试覆盖"; RefreshPanel(); }
                }
                if (DateTime.Now.Second < 2) foreach (var f in screens) f.Invalidate();
            }
            if (probing || ms < nextProbe) return;
            probing = true;
            Link state;
            try { state = await Task.Run(() => probe.Read()); }
            finally { probing = false; }
            if (quitting || panel.IsDisposed) return;
            nextProbe = elapsed.ElapsedMilliseconds + 4000;
            UpdateInputMode(state);
            lastState = state == Link.Streaming ? "检测到 UU 被控串流" :
                state == Link.Offline ? "当前未检测到串流" : "连接状态待确认";
            bool ask = reminder.Update(state, elapsed.ElapsedMilliseconds / 1000, Covered && previewUntil == 0);
            if (!ask || Covered || configuringPassword) ClosePrompt();
            else if (prompt == null) ShowPrompt();
            RefreshPanel();
        }
        void ShowPrompt()
        {
            prompt = new Form { Text = "UU 远程防窥", Icon = appIcon, Font = panel.Font, ClientSize = new Size(370, 128),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, TopMost = true };
            var msg = new Label { Text = "UU 远程已连接约 3 分钟，开启本机防窥吗？", AutoSize = true, Left = 15, Top = 18 };
            var yes = new Button { Text = "开启防窥", Left = 15, Top = 68, Width = 156, Height = 40 };
            var no = new Button { Text = "本次不开", Left = 184, Top = 68, Width = 166, Height = 40 };
            prompt.BackColor = Surface.Paper; prompt.ForeColor = Surface.Ink;
            Surface.Style(yes, true); Surface.Style(no, false);
            yes.Click += delegate { Switch(true, false); };
            no.Click += delegate { ClosePrompt(); reminder.Choose(); };
            var current = prompt;
            current.FormClosed += delegate {
                // A user closing the prompt also means "skip this session".
                if (prompt == current) { prompt = null; reminder.Choose(); }
            };
            current.Controls.AddRange(new Control[] { msg, yes, no });
            current.CancelButton = no;
            current.Show();
        }
        void ClosePrompt() { var f = prompt; prompt = null; if (f != null) f.Close(); }
        protected override void ExitThreadCore()
        {
            quitting = true; clock.Stop(); ClosePrompt(); DropWindows(); tray.Visible = false;
            streamCursor.Dispose();
            tray.Dispose(); menu.Dispose(); clock.Dispose(); panel.Dispose(); appIcon.Dispose();
            base.ExitThreadCore();
        }
    }
}
