using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace UUPrivacy
{
    internal sealed class Recovery
    {
        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);
        internal static bool ShuttingDown { get { return GetSystemMetrics(0x2000) != 0; } }

        readonly Queue<long> attempts = new Queue<long>();
        int missing;

        internal int Delay(long seconds)
        {
            while (attempts.Count > 0 && seconds - attempts.Peek() >= 600) attempts.Dequeue();
            if (attempts.Count >= 2) return 0;
            attempts.Enqueue(seconds);
            return 3000 * attempts.Count;
        }

        internal bool NeedsRepair(bool? present)
        {
            if (present != false) { missing = 0; return false; }
            if (++missing < 2) return false;
            missing = 0;
            return true;
        }

        // Never include arguments, wallpaper names or credential data in logs.
        internal static void Log(string message)
        {
            try
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string dir = Path.Combine(root, "UUPrivacy");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "lifecycle.log");
                if (File.Exists(path) && new FileInfo(path).Length > 131072)
                {
                    File.Copy(path, path + ".previous", true);
                    File.WriteAllText(path, "");
                }
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal int Supervise(bool tray)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            while (!Recovery.ShuttingDown)
            {
                int code;
                try
                {
                    var info = new ProcessStartInfo(Application.ExecutablePath,
                        tray ? "--tray-worker --tray" : "--tray-worker") { UseShellExecute = false };
                    using (var child = Process.Start(info))
                    {
                        child.WaitForExit();
                        code = child.ExitCode;
                    }
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    Log("launch_failed code=" + ex.NativeErrorCode);
                    return 1;
                }
                if (code == 0 || Recovery.ShuttingDown) break;
                int delay = Delay(elapsed.ElapsedMilliseconds / 1000);
                Log("unexpected_exit code=" + code + (delay == 0 ? " restart_limit" : " retry_ms=" + delay));
                if (delay == 0) return 1;
                Thread.Sleep(delay);
                tray = true;
            }
            return 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IconKey
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public Guid Guid;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("shell32.dll", ExactSpelling = true)]
        static extern int Shell_NotifyIconGetRect(ref IconKey key, out Rect bounds);
        [DllImport("user32.dll")]
        static extern IntPtr GetShellWindow();

        // .NET Framework NotifyIcon owns the native window and uID. If another
        // runtime does not expose them, keep its built-in TaskbarCreated handler.
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo window = typeof(NotifyIcon).GetField("window", Fields);
        static readonly FieldInfo id = typeof(NotifyIcon).GetField("id", Fields);
        internal static bool? Present(NotifyIcon icon)
        {
            if (GetShellWindow() == IntPtr.Zero) return null;
            if (!icon.Visible) return false;
            if (window == null || id == null || id.FieldType != typeof(int)) return null;
            NativeWindow native = window.GetValue(icon) as NativeWindow;
            if (native == null || native.Handle == IntPtr.Zero) return false;
            var key = new IconKey { Size = (uint)Marshal.SizeOf(typeof(IconKey)), Window = native.Handle,
                                    Id = (uint)(int)id.GetValue(icon) };
            Rect bounds;
            return Shell_NotifyIconGetRect(ref key, out bounds) >= 0;
        }
    }
}
