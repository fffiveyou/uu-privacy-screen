// Compile with the production sources, /main:UUPrivacy.CoverCheck, x64.
// From the project root in Windows PowerShell:
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /codepage:65001 /platform:x64 /target:exe /define:CANDIDATE /main:UUPrivacy.CoverCheck "/out:$env:TEMP\CheckCover.exe" tests\CheckCover.cs PrivacyScreen.cs Program.cs Dashboard.cs Unlock.cs Recovery.cs SessionMonitor.cs
// & "$env:TEMP\CheckCover.exe"
// Uses a temporary non-interactive desktop. Never switch to it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace UUPrivacy
{
    static class CoverCheck
    {
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, int access, IntPtr sa);
        [DllImport("user32", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32")] static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, int direction);
        [DllImport("user32")] static extern IntPtr GetActiveWindow();
        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")]
        static extern IntPtr GetStyle(IntPtr h, int index);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        static int Main()
        {
            IntPtr desktop = CreateDesktop("CoverTest-" + Guid.NewGuid().ToString("N"),
                IntPtr.Zero, IntPtr.Zero, 0, 0xc3, IntPtr.Zero);
            if (desktop == IntPtr.Zero) { Console.WriteLine("CreateDesktop failed " + Marshal.GetLastWin32Error()); return 2; }
            int result = 1;
            var worker = new Thread(delegate()
            {
                if (!SetThreadDesktop(desktop)) { Console.WriteLine("SetThreadDesktop failed " + Marshal.GetLastWin32Error()); return; }
                try { Run(desktop); result = 0; } catch (Exception ex) { Console.WriteLine(ex); }
            });
            worker.IsBackground = true;
            worker.Start();
            if (!worker.Join(40000)) return 3;
            CloseDesktop(desktop);
            return result;
        }
        static void Check(bool value, string name)
        {
            if (!value) throw new Exception("Failed: " + name);
        }
        static bool Above(Form front, Form back)
        {
            return IsAbove(front.Handle, back.Handle);
        }
        static bool IsAbove(IntPtr front, IntPtr h)
        {
            for (int i = 0; i < 100 && h != IntPtr.Zero; ++i)
            {
                h = GetWindow(h, 3);
                if (h == front) return true;
            }
            return false;
        }
        static Form Popup(Rectangle bounds)
        {
            return new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false, Bounds = bounds, TopMost = true };
        }
        static void OtherThread(IntPtr desktop, Form cover)
        {
            using (var ready = new ManualResetEvent(false))
            using (var release = new ManualResetEvent(false))
            {
                IntPtr other = IntPtr.Zero;
                Exception failure = null;
                var worker = new Thread(delegate()
                {
                    try
                    {
                        if (!SetThreadDesktop(desktop)) throw new Exception("desktop binding");
                        using (var toast = Popup(new Rectangle(40, 40, 320, 120)))
                        {
                            toast.Show(); other = toast.Handle;
                            ready.Set();
                            while (!release.WaitOne(5)) Application.DoEvents();
                        }
                    }
                    catch (Exception ex) { failure = ex; ready.Set(); }
                });
                worker.IsBackground = true;
                worker.Start();
                try
                {
                    Check(ready.WaitOne(3000) && failure == null && other != IntPtr.Zero, "popup worker");
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    do { Application.DoEvents(); Thread.Sleep(2); }
                    while (!IsAbove(cover.Handle, other) && watch.ElapsedMilliseconds < 1500);
                    Check(IsAbove(cover.Handle, other), "separate UI thread");
                }
                finally { release.Set(); worker.Join(2000); }
                Check(failure == null, "worker disposal");
            }
        }
        // Exercise our own controls on this test desktop, without global input.
        static void RaiseEvent(Control target, string name, EventArgs args)
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            target.GetType().GetMethod(name, flags).Invoke(target, new object[] { args });
        }
        static void Pump(int ms)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(8); }
        }
        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        static extern bool PostToTestWindow(IntPtr window, int message, IntPtr key, IntPtr flags);
        static void CheckWindowMessages()
        {
            int requests = 0;
            var rect = new Rectangle(0, 0, 820, 640);
            PasswordWindow prompt = null;
            using (var cover = new PrivacyScreen(rect, null, delegate {
                ++requests;
                prompt = new PasswordWindow(SystemIcons.Application, null, rect,
                    delegate { throw new Exception("unexpected unlock"); }, delegate { return true; });
                prompt.Show();
            }, false))
            {
                cover.EnableKeyboardWake(true);
                cover.Show(); cover.Activate(); Pump(80);
                foreach (Keys key in new[] { Keys.Space, Keys.Enter })
                {
                    int before = requests;
                    var vk = new IntPtr((int)key);
                    Check(PostToTestWindow(cover.Handle, 0x100, vk, new IntPtr(1)), "test down");
                    Check(PostToTestWindow(cover.Handle, 0x100, vk, new IntPtr(0x40000001)), "test repeat");
                    Pump(80);
                    Check(requests == before, "no prompt on held key");
                    Check(PostToTestWindow(cover.Handle, 0x101, vk, new IntPtr(0xC0000001L)), "test up");
                    Pump(120);
                    Check(requests == before + 1 && prompt != null && !prompt.IsDisposed, "wake on release");
                    var entry = prompt.ActiveControl as TextBox;
                    Check(entry != null && entry.Focused && entry.TextLength == 0, "wake key not typed");
                    Check(PostToTestWindow(entry.Handle, 0x100, new IntPtr(27), new IntPtr(1)), "test Esc");
                    Pump(80);
                    Check(prompt.IsDisposed && !cover.IsDisposed, "Esc leaves cover alive");
                    cover.Activate(); Pump(40);
                }
            }
            Console.WriteLine("PASS: private desktop WM_KEYDOWN, repeat, WM_KEYUP, empty focused prompt, Esc");
        }

        static void CheckWakeAndIdle()
        {
            int wakes = 0;
            var rect = new Rectangle(0, 0, 820, 640);
            var click = new MouseEventArgs(MouseButtons.Left, 1, 8, 8, 0);
            using (var cover = new PrivacyScreen(rect, null, delegate { wakes++; }, false))
            using (var corner = new PrivacyScreen(new Rectangle(10,10,36,36), null, delegate { wakes++; }, true))
            {
                Check(!cover.HandleWakeKey(Keys.Space, true, false), "unknown state is gated");
                cover.EnableKeyboardWake(true);
                RaiseEvent(cover, "OnMouseMove", click);
                RaiseEvent(cover, "OnMouseDown", click);
                RaiseEvent(cover, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, 8, 8, 0));
                var closing = new FormClosingEventArgs(CloseReason.UserClosing, false);
                RaiseEvent(cover, "OnFormClosing", closing);
                Check(closing.Cancel && wakes == 0, "no mouse or implicit close wake");
                foreach (Keys key in new[] { Keys.Space, Keys.Enter })
                {
                    int before = wakes;
                    cover.HandleWakeKey(key, false, false);
                    cover.HandleWakeKey(key, true, true);
                    cover.HandleWakeKey(key, false, false);
                    cover.HandleWakeKey(key | Keys.Control, true, false);
                    cover.HandleWakeKey(key, false, false);
                    cover.HandleWakeKey(key, true, false);
                    RaiseEvent(cover, "OnDeactivate", EventArgs.Empty);
                    cover.HandleWakeKey(key, false, false);
                    cover.HandleWakeKey(key, true, false);
                    cover.EnableKeyboardWake(false);
                    cover.EnableKeyboardWake(true);
                    cover.HandleWakeKey(key, false, false);
                    Check(wakes == before, "orphan, modifier, loss of focus and link change");
                    Check(cover.HandleWakeKey(key, true, false), "consume initial keydown");
                    for (int i = 0; i < 20; ++i)
                        Check(cover.HandleWakeKey(key, true, true), "consume repeat");
                    Check(wakes == before, "no wake before release");
                    cover.HandleWakeKey(key, false, false);
                    cover.HandleWakeKey(key, false, false);
                    Check(wakes == before + 1, "wake exactly once");
                }
                cover.HandleWakeKey(Keys.Space, true, false);
                cover.AllowRemoteInput(true);
                RaiseEvent(cover, "OnMouseDown", click);
                Check(!cover.HandleWakeKey(Keys.Space, false, false) &&
                      !cover.HandleWakeKey(Keys.Enter, true, false) &&
                      !cover.HandleWakeKey(Keys.Enter, false, false), "remote keys not handled");
                RaiseEvent(corner, "OnMouseDown", click);
                Check(wakes == 3, "corner lock during remote control");
                cover.AllowRemoteInput(false);
                cover.HandleWakeKey(Keys.Space, false, false);
                Check(wakes == 3, "no late local wake after remote transition");
                RaiseEvent(corner, "OnMouseDown", click);
                Check(wakes == 4, "explicit unknown-state fallback");
            }
            foreach (Link link in Enum.GetValues(typeof(Link)))
            {
                Check(!TrayApp.LocalKeys(link, true), "stream veto");
                Check(TrayApp.LocalKeys(link, false) == (link == Link.Offline), "offline only");
            }
            for (int i = 0; i < 8; ++i)
                Check(TrayApp.HidePointer((i&1)!=0,(i&2)!=0,(i&4)!=0) == (i == 1), "cursor lifetime");
            int attempts = 0;
            Check(StreamCursor.RetryRestore(delegate { return ++attempts == 2; }) && attempts == 2, "restore retry");
            attempts = 0;
            Check(!StreamCursor.RetryRestore(delegate { attempts++; return false; }) && attempts == 3, "bounded retries");
            var marker = new ManualResetEvent(false);
            var calls = new List<bool>();
            bool fail = false;
            using (var cursor = new StreamCursor(marker, delegate(bool show) { calls.Add(show); return !fail; }))
            {
                Check(cursor.SetHidden(true) && marker.WaitOne(0), "arm restore before hiding");
                Check(cursor.SetHidden(true) && calls.Count == 1, "no duplicate hide");
                fail = true;
                Check(!cursor.SetHidden(false) && marker.WaitOne(0), "retain guard on failure");
                fail = false;
                Check(cursor.SetHidden(false) && !marker.WaitOne(0), "release guard on success");
                fail = true;
                Check(!cursor.SetHidden(true) && !marker.WaitOne(0), "hide failed");
                fail = false;
                Check(cursor.SetHidden(true), "arm before dispose");
            }
            Check(calls.Count == 6 && calls[5], "restore on dispose");
            Console.WriteLine("PASS: local key pairs, repeat, remote bypass, click, cursor policy (mock calls)");
            int unlocks = 0;
            // Foreground ownership is injected only on the non-interactive desktop.
            using (var denied = new PasswordWindow(SystemIcons.Application, null, rect,
                delegate { unlocks++; }, delegate { return false; }))
            {
                denied.Show(); Pump(120);
                Check(denied.IsDisposed && unlocks == 0, "foreground denied closes prompt");
            }
            using (var lost = new PasswordWindow(SystemIcons.Application, null, rect,
                delegate { unlocks++; }, delegate { return true; }))
            {
                lost.Show(); Pump(120);
                TextBox field = null;
                foreach (Control item in lost.Controls) if (item is TextBox) field = (TextBox)item;
                Check(field != null && field.Visible && field.Focused && !field.ReadOnly,
                      "entry has focus before typing");
                field.Text = "test";
                RaiseEvent(lost, "OnDeactivate", EventArgs.Empty);
                Check(field.TextLength == 0 && !field.Visible, "immediate clear on focus loss");
                Pump(100);
                Check(lost.IsDisposed && unlocks == 0, "focus loss closes without unlock");
            }
            Console.WriteLine("PASS: foreground denial, focus and immediate clear");
            using (var form = new PasswordWindow(SystemIcons.Application, null, rect, delegate { unlocks++; }, delegate { return true; }))
            {
                form.Show(); Pump(100);
                TextBox field = null;
                foreach (Control item in form.Controls) if (item is TextBox) field = (TextBox)item;
                Check(field != null && field.TextLength == 0, "empty entry on open");
                Pump(1700);
                field.Text = "test";
                Pump(13700);
                Check(!form.IsDisposed && field.TextLength == 4, "entry resets idle deadline");
                Pump(1700);
                Check(form.IsDisposed && unlocks == 0, "idle closes prompt only");
            }
            using (var form = new PasswordWindow(SystemIcons.Application, null, rect, delegate { unlocks++; }, delegate { return true; }))
            {
                form.Show(); Pump(100);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var result = form.GetType().GetMethod("ProcessCmdKey", flags).Invoke(form,
                    new object[] { new Message(), Keys.Escape });
                Check((bool)result && form.IsDisposed && unlocks == 0, "Esc");
            }
            Console.WriteLine("PASS: 15 second idle, activity reset and Esc");
        }

        static void CheckLayout(Dashboard panel)
        {
            foreach (Control a in panel.Controls)
            {
                if (!a.Visible) continue;
                Check(panel.ClientRectangle.Contains(a.Bounds), "inside panel: " + a.Text);
                foreach (Control b in panel.Controls)
                    if (b.Visible && a != b) Check(!a.Bounds.IntersectsWith(b.Bounds), "overlap: " + a.Text + " / " + b.Text);
            }
        }

        static void Snapshot(Dashboard panel, string name)
        {
            Pump(50);
            CheckLayout(panel);
            using (var image = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name),
                    System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        static void CheckActions(Dashboard panel, bool covered, string action)
        {
            // Also inspect hidden controls. No other action should remain in the panel.
            foreach (Control c in panel.Controls)
                if (c is Button)
                    Check(c == panel.Toggle || c == panel.Preview || c == panel.Choose || c == panel.Follow,
                        "unexpected panel button: " + c.Text);
            Check(panel.Toggle.Visible && panel.Toggle.Text == action, "primary action");
            Check(panel.Preview.Visible == !covered && panel.Preview.Enabled == !covered, "preview availability");
            Check(panel.Preview.Right == panel.ClientSize.Width - panel.Toggle.Left, "matching left/right margins");
            Check(covered ? panel.Toggle.Right == panel.Preview.Right : panel.Toggle.Right < panel.Preview.Left,
                "primary action width, form=" + panel.ClientSize.Width + " action=" + panel.Toggle.Right + " preview=" + panel.Preview.Right);
            CheckLayout(panel);
        }

        static void CheckPanelSizes(Dashboard panel)
        {
            string file = "很长很长的壁纸文件名 & 城市山景和远方的云雾.png";
            string help = "看到本机密码框再输入。按 Esc 或闲置 15 秒返回。";
            var heading = (Landscape)panel.Controls[0];
            foreach (var dpi in new[] { 96, 120, 144, 192, 96 })
            {
                panel.FitDpi(dpi);
                foreach (var size in new[] { new Size(360,400), new Size(375,484), new Size(472,484),
                    new Size(680,400), new Size(680,620) })
                {
                    panel.ClientSize = new Size(size.Width*dpi/96, size.Height*dpi/96);
                    panel.Present("未检测到远程连接", false, false, null, file, help);
                    CheckActions(panel, false, "开启防窥");
                    bool found = false;
                    foreach (Control c in panel.Controls)
                    {
                        if (c is Button || c is CheckBox) Check(c.Height >= 44*dpi/96-1, "target height");
                        if (c.Text != help) continue;
                        found = true;
                        using (var g = c.CreateGraphics())
                        using (var f = new Font("Microsoft YaHei UI", 13*panel.Density, GraphicsUnit.Pixel))
                        using (var format = new StringFormat(StringFormat.GenericTypographic))
                        {
                            int count, lines;
                            format.FormatFlags = StringFormatFlags.LineLimit;
                            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                            g.MeasureString(help, f, c.ClientSize, format, out count, out lines);
                            Check(count == help.Length, "full keyboard hint fits");
                        }
                    }
                    Check(found, "hint control");
                    panel.Present("UU 远程已连接", true, true, 8, file, TrayApp.RemoteUnlockHint, 2);
                    CheckActions(panel, true, "结束预览");
                    Check(heading.AccessibleName.Contains("剩余 8 秒"), "preview announcement");
                    panel.Present("正在确认远程连接", false, true, null, file, help, 2, true);
                    CheckActions(panel, true, "退出防窥模式");
                    Check(heading.AccessibleName.Contains("遮罩恢复中") && !heading.AccessibleName.Contains("已覆盖"),
                        "no coverage claim while rebuilding");
                    panel.Present("UU 远程已连接", true, true, null, file, TrayApp.RemoteUnlockHint, 2);
                    Check(heading.AccessibleName.Contains("已覆盖 2 块屏幕"), "recovered state");
                }
            }
            Console.WriteLine("PASS: status announcements, 5 client sizes at 100/125/150/200 percent and back");
        }

        static void RenderPanel()
        {
            using (var panel = new Dashboard { FormBorderStyle = FormBorderStyle.None })
            {
                Check(TrayApp.ConnectionText(Link.Offline, true, false) == "正在确认远程连接", "remote grace");
                Check(TrayApp.ConnectionText(Link.Unknown, false, false) == "连接状态待确认", "unknown link");
                Check(TrayApp.ConnectionText(Link.Streaming, true, false) == "UU 远程已连接", "known link");
                panel.FitDpi(96);
                panel.ClientSize = new Size(472,484);
                panel.Login.Checked = true;
                panel.Present("未检测到远程连接", false, false, null, null, "远程连接约 3 分钟后，会提醒你开启防窥。");
                panel.Show(); Pump(60);
                CheckActions(panel, false, "开启防窥");
                Check(panel.Choose.Enabled && !panel.Follow.Visible, "idle wallpaper controls");
                Snapshot(panel, "panel.png");
                // After the first click, the expanded toggle occupies the preview button's position.
                int actions = 0;
                panel.Toggle.Click += delegate { actions++; };
                panel.Preview.Click += delegate {
                    panel.Present("UU 远程已连接", true, true, 15, null, "串流预览");
                };
                var spot = new Point(panel.Preview.Left + panel.Preview.Width / 2,
                    panel.Preview.Top + panel.Preview.Height / 2);
                panel.Preview.Select();
                Check(panel.Preview.Focused, "focus before preview");
                panel.Preview.PerformClick();
                Check(panel.Toggle.Focused, "focus stays on action, away from settings");
                var secondClick = panel.GetChildAtPoint(spot) as Button;
                Check(secondClick == panel.Toggle, "second click lands on expanded button");
                secondClick.PerformClick();
                Check(actions == 0, "double click must not immediately end preview");
                Pump(SystemInformation.DoubleClickTime + 40);
                panel.Present("UU 远程已连接", true, true, 14, null, TrayApp.RemoteUnlockHint);
                panel.Toggle.PerformClick();
                Check(actions == 1, "manual end preview after double click interval");
                panel.Present("UU 远程已连接", true, false, null, null, "已连接");
                panel.Toggle.PerformClick();
                Check(actions == 2, "primary action available after preview");
                Console.WriteLine("PASS: preview double click, countdown and deliberate exit");
                panel.Present("UU 远程已连接", true, false, null, null, "远程连接约 3 分钟后，会提醒你开启防窥。");
                CheckActions(panel, false, "开启防窥");
                panel.Present("UU 远程已连接", true, true, null, null,
                    TrayApp.RemoteUnlockHint, 2);
                CheckActions(panel, true, "退出防窥模式");
                Check(!panel.Choose.Enabled, "wallpaper disabled during cover");
                Snapshot(panel, "panel-active.png");
                panel.Present("UU 远程已连接", true, true, null, null, "请在控制端确认是否退出防窥。");
                CheckActions(panel, true, "退出防窥模式");
                panel.Present("连接状态待确认", false, true, null, null, "键盘唤醒已暂停。");
                CheckActions(panel, true, "退出防窥模式");
                panel.Present("未检测到远程连接", false, true, 15, null, "按空格或回车，看到密码框再输入。");
                CheckActions(panel, true, "结束预览");
                RaiseEvent(panel.Login, "OnClick", EventArgs.Empty);
                Check(!panel.Login.Checked, "switch row toggles");
                RaiseEvent(panel.HidePointer, "OnClick", EventArgs.Empty);
                Check(!panel.HidePointer.Checked, "cursor option toggles");
                panel.Present("连接状态待确认", false, false, null,
                    "很长很长的壁纸文件名 & 城市山景和远方的云雾.png", "远程连接约 3 分钟后，会提醒你开启防窥。");
                Check(panel.Follow.Visible && panel.Follow.Enabled && panel.Choose.Enabled, "restore wallpaper controls");
                CheckActions(panel, false, "开启防窥");
                panel.Toggle.Select();
                foreach (Control target in new Control[] { panel.Preview, panel.Follow, panel.Choose, panel.Login, panel.HidePointer })
                {
                    Check(panel.SelectNextControl(panel.ActiveControl, true, true, true, false)
                        && panel.ActiveControl == target, "keyboard tab order: " + target.Text);
                }
                panel.FitDpi(120);
                CheckActions(panel, false, "开启防窥");
                panel.Present("UU 远程已连接", true, true, 15, "example.jpg", "串流预览");
                Check(!panel.Follow.Enabled, "wallpaper disabled during preview");
                CheckActions(panel, true, "结束预览");
                panel.FitDpi(144);
                CheckActions(panel, true, "结束预览");
                CheckPanelSizes(panel);
                Console.WriteLine("PASS: dashboard actions, wallpaper, tab order, settings and scaling");
            }
        }

        static void Run(IntPtr desktop)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            RenderPanel();
            CheckWindowMessages();
            CheckWakeAndIdle();
            var left = new Rectangle(0, 0, 500, 300);
            var right = new Rectangle(500, 0, 500, 300);
            using (var first = new PrivacyScreen(left, null, delegate {}, false))
            using (var second = new PrivacyScreen(right, null, delegate {}, false))
            using (var corner = new PrivacyScreen(new Rectangle(438,240,36,36), null, delegate {}, true))
            using (var password = Popup(new Rectangle(60,60,240,140)))
            using (var popup = Popup(new Rectangle(80, 80, 240, 70)))
            {
                first.AllowRemoteInput(true);
                second.AllowRemoteInput(true);
                first.Prepare(); second.Prepare(); corner.Prepare();
                first.Show(); second.Show(); corner.Show();
                popup.Show();
                Application.DoEvents();
                Check(Above(popup, first), "popup over baseline");
                Console.WriteLine("Baseline: later topmost popup above cover");
#if CANDIDATE
                var screens = new List<PrivacyScreen> { first, second };
                var buttons = new List<PrivacyScreen> { corner };
                var active = GetActiveWindow();
                using (var guard = new CoverOrder(screens, buttons, delegate { return password; }))
                {
                    Check(guard.Repair() && Above(first, popup), "repair");
                    Check(!guard.Repair(), "stable");
                    Check(active == GetActiveWindow(), "focus");
                    Check(Above(corner, first) && !password.Visible, "visible controls only");
                    password.Show();
                    var cases = new[] { new Rectangle(550, 80, 320, 120),
                        new Rectangle(250, 150, 180, 38), new Rectangle(0, 260, 1000, 40) };
                    foreach (var rect in cases)
                    {
                        popup.Hide(); popup.Bounds = rect; popup.Show();
                        active = GetActiveWindow();
                        Check(Above(popup, first), "new obstruction");
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        do { Application.DoEvents(); Thread.Sleep(2); }
                        while (!Above(first, popup) && watch.ElapsedMilliseconds < 1500);
                        Console.WriteLine("Restored {0} after {1} ms", rect, watch.ElapsedMilliseconds);
                        Check(Above(first, popup) && Above(second, popup), "both covers");
                        Check(Above(password, corner) && Above(corner, first), "unlock order");
                        Check(active == GetActiveWindow(), "no activation");
                        Check(!guard.Repair(), "stable after popup");
                    }
                    for (int i = 0; i < 50; i++)
                    {
                        Check(SetWindowPos(popup.Handle, new IntPtr(-1), 0,0,0,0,0x213), "move popup up");
                        Check(guard.Repair() && Above(first, popup) && Above(second, popup), "repeat");
                    }
                    Check((GetStyle(first.Handle, -20).ToInt64() & 0x08000020) == 0x08000020, "pass-through");
                    password.Hide(); corner.Hide();
                    first.AllowRemoteInput(false);
                    Check(SetWindowPos(popup.Handle, new IntPtr(-1), 0,0,0,0,0x213), "move existing window");
                    Thread.Sleep(300); Application.DoEvents();
                    Check(Above(first, popup) && !corner.Visible && !password.Visible, "timer, hidden controls");
                    Check((GetStyle(first.Handle, -20).ToInt64() & 0x08000020) == 0, "local input");
                    OtherThread(desktop, first);
                    first.Hide();
                    Check(guard.Repair() && first.Visible && Above(first, popup), "hidden main cover");
                    Check(!guard.Repair(), "stable after recovery");
                    second.WindowState = FormWindowState.Minimized;
                    Check(guard.Repair() && second.WindowState == FormWindowState.Normal && Above(second, popup), "minimized cover");
                    Check(!guard.Repair(), "stable after restore");
                    Console.WriteLine("PASS: separate UI thread, hidden cover and minimized cover");
                }
                popup.Hide(); popup.Show();
                Thread.Sleep(300); Application.DoEvents();
                Check(Above(popup, first), "guard disposed");
                Console.WriteLine("PASS: order, 50 repeats, input styles, focus, hidden controls, timer and cleanup");
#endif
            }
        }
    }
}
