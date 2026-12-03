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
        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\UUPrivacy.ShowPanel.v1", out first))
            {
                if (!first) { wake.Set(); return; }
                using (var app = new TrayApp(wake, args.Contains("--tray"), args.Contains("--preview")))
                    Application.Run(app);
            }
        }
    }


    sealed class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "UUPrivacyReminder";
        const string PreferencesKey = @"Software\UUPrivacy";
        readonly Form panel = new Form();
        readonly Label status = new Label(), hint = new Label();
        readonly Button toggle = new Button();
        readonly Button preview = new Button();
        readonly Button chooseWallpaper = new Button(), followDesktop = new Button();
        readonly Label wallpaperStatus = new Label();
        string wallpaperPath;
        readonly CheckBox login = new CheckBox();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly HostProbe probe = new HostProbe();
        readonly Reminder reminder = new Reminder();
        readonly Stopwatch elapsed = Stopwatch.StartNew();
        readonly EventWaitHandle wake;
        List<PrivacyScreen> screens = new List<PrivacyScreen>();
        List<PrivacyScreen> corners = new List<PrivacyScreen>();
        PasswordWindow password;
        PhoneConfirmation phone;
        readonly Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        bool streaming;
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
            panel.Font = new Font("Microsoft YaHei UI", 10f);
            panel.ClientSize = new Size(400, 306);
            panel.AutoScaleMode = AutoScaleMode.Dpi;
            panel.StartPosition = FormStartPosition.CenterScreen;
            panel.FormBorderStyle = FormBorderStyle.FixedDialog;
            panel.MaximizeBox = false;
            panel.FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; panel.Hide(); }
            };
            status.SetBounds(22, 20, 358, 40); status.AutoEllipsis = true;
            toggle.SetBounds(22, 70, 172, 40);
            preview.SetBounds(206, 70, 172, 40); preview.Text = "预览 15 秒";
            chooseWallpaper.SetBounds(22, 127, 172, 34); chooseWallpaper.Text = "选择锁屏壁纸…";
            followDesktop.SetBounds(206, 127, 172, 34); followDesktop.Text = "跟随桌面壁纸";
            wallpaperStatus.SetBounds(22, 170, 356, 32); wallpaperStatus.AutoEllipsis = true;
            login.SetBounds(22, 215, 360, 30); login.Text = "登录 Windows 后在托盘运行";
            hint.SetBounds(22, 254, 366, 43);
            panel.Controls.AddRange(new Control[] { status, toggle, preview, chooseWallpaper, followDesktop,
                wallpaperStatus, login, hint });
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PreferencesKey))
                    wallpaperPath = key == null ? null : key.GetValue("WallpaperPath") as string;
            }
            catch { wallpaperPath = null; }
            var handle = panel.Handle;
            toggle.Click += delegate { if (Covered) RequestExit(); else Switch(true, false); };
            preview.Click += delegate { Switch(true, true); };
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
            var action = menu.Items.Add("开启防窥", null, delegate { if (Covered) ShowPanel(); else Switch(true, false); });
            menu.Opening += delegate { action.Text = Covered ? "打开解锁面板" : "开启防窥"; };
            menu.Items.Add("退出应用", null, delegate { if (Covered) RequestPassword(); else ExitThread(); });
            tray.Icon = appIcon; tray.Text = "UU 远程防窥"; tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowPanel(); }; tray.Visible = true;
            RefreshPanel();
            if (!hidden || timedPreview) ShowPanel();
            clock.Tick += delegate { Tick(); };
            clock.Start();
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
        void RefreshPanel()
        {
            status.Text = (Covered ? (previewUntil > 0 ? "正在预览防窥屏" : "防窥已开启") : "防窥已关闭") + "　·　" + lastState;
            toggle.Text = Covered ? "退出防窥模式" : "开启防窥";
            preview.Enabled = !Covered;
            chooseWallpaper.Enabled = !Covered;
            followDesktop.Enabled = !Covered && !String.IsNullOrEmpty(wallpaperPath);
            wallpaperStatus.Text = String.IsNullOrEmpty(wallpaperPath) ? "壁纸　跟随桌面壁纸" :
                "壁纸　" + Path.GetFileName(wallpaperPath);
            hint.Text = "远程约 3 分钟后提醒一次。\r\n本机用防窥密码解锁，手机可点「退出防窥模式」。";
        }
        void RequestPassword()
        {
            if (!Covered) return;
            if (password != null) { password.Activate(); return; }
            var screen = screens.FirstOrDefault(s => s.Bounds.Contains(Cursor.Position)) ?? screens[0];
            var background = screen.CreateSignInBackdrop();
            var f = new PasswordWindow(appIcon, background, screen.Bounds, delegate { Switch(false, false); });
            try { PrivacyScreen.Exclude(f.Handle); }
            catch { f.Dispose(); background.Dispose(); return; }
            password = f; screen.SetSignInBackdrop(background);
            f.FormClosed += delegate {
                password = null;
                if (!screen.IsDisposed) screen.SetSignInBackdrop(null);
                background.Dispose();
            };
            f.Show(); f.Activate();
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
            phone = f; f.FormClosed += delegate { phone = null; };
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
            if (!timed) { reminder.Choose(); ClosePrompt(); }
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
                streaming = probe.Read() == Link.Streaming; missingStream = 0;
                if (!timed && streaming) PreparePhonePanel();
                Rebuild();
                previewUntil = timed ? elapsed.ElapsedMilliseconds + 15000 : 0;
                RefreshPanel();
            }
            catch (Exception ex) { DropWindows(); RefreshPanel(); Error("防窥未开启。\r\n" + ex.Message); }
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
            if (allow == streaming) return;
            streaming = allow;
            if (!Covered) return;
            foreach (var s in screens) s.AllowRemoteInput(allow);
            foreach (var c in corners) c.Visible = allow;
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
                    var f = new PrivacyScreen(d.Bounds, wallpaper, RequestPassword, false);
                    f.AllowRemoteInput(streaming);
                    fresh.Add(f); f.Prepare();
                    int size = Math.Max(30, Math.Min(48, d.Bounds.Height / 32));
                    var rect = new Rectangle(d.Bounds.Right - size - 24, d.Bounds.Bottom - size - 24, size, size);
                    var c = new PrivacyScreen(rect, null, RequestPassword, true);
                    buttons.Add(c); c.Prepare();
                }
                foreach (var f in fresh) f.Show();
                foreach (var c in buttons) c.Visible = streaming;
            }
            catch { foreach (var f in fresh.Concat(buttons)) f.Dispose(); throw; }
            if (password != null) password.Close();
            foreach (var old in screens) old.Dispose();
            foreach (var old in corners) old.Dispose();
            screens = fresh;
            corners = buttons;
            geometry = Geometry(displays);
            if (!streaming && screens.Count > 0) screens[0].Activate();
        }
        void DropWindows()
        {
            if (password != null) password.Close();
            if (phone != null) phone.Close();
            foreach (var c in corners) c.Dispose();
            corners.Clear();
            foreach (var f in screens) f.Dispose();
            screens.Clear();
            if (wallpaper != null) { wallpaper.Dispose(); wallpaper = null; }
        }
        async void Tick()
        {
            if (quitting) return;
            if (wake.WaitOne(0)) ShowPanel();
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
            if (quitting) return;
            nextProbe = elapsed.ElapsedMilliseconds + 4000;
            UpdateInputMode(state);
            lastState = state == Link.Streaming ? "检测到 UU 被控串流" :
                state == Link.Offline ? "当前未检测到串流" : "连接状态待确认";
            bool ask = reminder.Update(state, elapsed.ElapsedMilliseconds / 1000, Covered && previewUntil == 0);
            if (!reminder.InSession) ClosePrompt();
            if (ask && !Covered && prompt == null) ShowPrompt();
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
            tray.Dispose(); menu.Dispose(); clock.Dispose(); panel.Dispose(); appIcon.Dispose();
            base.ExitThreadCore();
        }
    }
}
