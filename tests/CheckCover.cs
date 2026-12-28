// Compile with the production sources, /main:UUPrivacy.CoverCheck, x64.
// From the project root in Windows PowerShell:
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /codepage:65001 /platform:x64 /target:exe /define:CANDIDATE /main:UUPrivacy.CoverCheck "/out:$env:TEMP\CheckCover.exe" tests\CheckCover.cs PrivacyScreen.cs Program.cs Unlock.cs Recovery.cs SessionMonitor.cs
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
        static void CheckWakeAndIdle()
        {
            int wakes = 0;
            var rect = new Rectangle(0, 0, 820, 640);
            var click = new MouseEventArgs(MouseButtons.Left, 1, 8, 8, 0);
            using (var cover = new PrivacyScreen(rect, null, delegate { wakes++; }, false))
            using (var corner = new PrivacyScreen(new Rectangle(10,10,36,36), null, delegate { wakes++; }, true))
            {
                RaiseEvent(cover, "OnKeyDown", new KeyEventArgs(Keys.Space));
                RaiseEvent(cover, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                RaiseEvent(cover, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, 8, 8, 0));
                Check(wakes == 0, "no keyboard or secondary button activation");
                RaiseEvent(cover, "OnMouseDown", click);
                Check(wakes == 1, "local click");
                cover.AllowRemoteInput(true);
                RaiseEvent(cover, "OnMouseDown", click);
                RaiseEvent(cover, "OnKeyDown", new KeyEventArgs(Keys.Space));
                RaiseEvent(cover, "OnKeyDown", new KeyEventArgs(Keys.Enter));
                Check(wakes == 1, "remote typing and ordinary clicks");
                RaiseEvent(corner, "OnMouseDown", click);
                Check(wakes == 2, "explicit corner button");
            }
            for (int i = 0; i < 16; ++i)
                Check(TrayApp.CanWake((i&1)!=0,(i&2)!=0,(i&4)!=0,(i&8)!=0) == (i==3), "wake conditions");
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
            Console.WriteLine("PASS: 16 panel states, local/remote click, cursor guard (mock system calls)");
            int unlocks = 0;
            using (var form = new PasswordWindow(SystemIcons.Application, null, rect, delegate { unlocks++; }))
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
            using (var form = new PasswordWindow(SystemIcons.Application, null, rect, delegate { unlocks++; }))
            {
                form.Show(); Pump(100);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var result = form.GetType().GetMethod("ProcessCmdKey", flags).Invoke(form,
                    new object[] { new Message(), Keys.Escape });
                Check((bool)result && form.IsDisposed && unlocks == 0, "Esc");
            }
            Console.WriteLine("PASS: 15 second idle, activity reset and Esc");
        }

        static void RenderPanel()
        {
            using (var panel = new Form())
            {
                var toggle = new Button { Text = "退出防窥模式" };
                var preview = new Button { Enabled = false };
                var wake = new Button();
                var hidePointer = new CheckBox { Checked = true };
                var status = new Label { Text = "防窥已开启" };
                var connection = new Label { Text = "检测到 UU 被控串流" };
                var wallpaper = new Label { Text = "壁纸　跟随桌面壁纸" };
                var hint = new Label { Text = "点「串流唤醒」在电脑上输入密码。\r\n手机端可点「退出防窥模式」完成确认。" };
                panel.FormBorderStyle = FormBorderStyle.None;
                Surface.BuildPanel(panel, status, connection, toggle, preview, wallpaper,
                    new Button { Enabled = false }, new Button { Enabled = false },
                    new CheckBox { Checked = true }, hint, wake, hidePointer);
                int wakes = 0;
                TrayApp.BindWakeClick(wake, delegate { wakes++; });
                panel.Show(); Pump(60);
                wake.PerformClick();
                RaiseEvent(wake, "OnMouseClick", new MouseEventArgs(MouseButtons.Right, 1, 5, 5, 0));
                Check(wakes == 0, "no keyboard or secondary activation of wake button");
                RaiseEvent(wake, "OnMouseClick", new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0));
                wake.Enabled = false;
                RaiseEvent(wake, "OnMouseClick", new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0));
                Check(wakes == 1, "only enabled primary click wakes");
                wake.Enabled = true;
                Console.WriteLine("PASS: panel button primary click only");
                Check(wake.Text == "串流唤醒" && !wake.Bounds.IntersectsWith(preview.Bounds) &&
                    wake.Right <= panel.ClientSize.Width && !toggle.Bounds.IntersectsWith(preview.Bounds), "panel layout");
                using (var bitmap = new Bitmap(panel.Width, panel.Height))
                {
                    panel.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "panel.png"),
                        System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }

        static void Run(IntPtr desktop)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            RenderPanel();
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
