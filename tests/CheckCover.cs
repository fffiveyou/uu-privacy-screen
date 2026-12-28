// Compile alongside PrivacyScreen.cs with /main:UUPrivacy.CoverCheck, x64.
// Example from the project root in Windows PowerShell (omit /define:CANDIDATE for the old code):
// & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /codepage:65001 /platform:x64 /target:exe /define:CANDIDATE /main:UUPrivacy.CoverCheck "/out:$env:TEMP\CheckCover.exe" tests\CheckCover.cs PrivacyScreen.cs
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
            if (!worker.Join(15000)) return 3;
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
        static void Run(IntPtr desktop)
        {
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
