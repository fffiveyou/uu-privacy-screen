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
    // Only a supervised worker may hide the shared Windows cursor. The launcher
    // holds a separate recovery flag for each worker, including duplicate starts.
    internal sealed class StreamCursor : IDisposable
    {
        const string Flag = "UU_PRIVACY_CURSOR_GUARD";
        [DllImport("Magnification.dll", ExactSpelling = true)]
        static extern bool MagInitialize();
        [DllImport("Magnification.dll", ExactSpelling = true)]
        static extern bool MagShowSystemCursor(bool show);
        [DllImport("Magnification.dll", ExactSpelling = true)]
        static extern bool MagUninitialize();
        readonly System.Threading.EventWaitHandle pending;
        readonly Func<bool, bool> setVisible;
        bool hidden;

        internal StreamCursor(System.Threading.EventWaitHandle marker, Func<bool, bool> change)
        { pending = marker; setVisible = change; }

        static bool RestoreAfterExit()
        {
            try
            {
                if (!MagInitialize()) return false;
                try { return MagShowSystemCursor(true); }
                finally { MagUninitialize(); }
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }
        static bool Change(bool show)
        {
            try
            {
                if (show)
                {
                    if (!MagShowSystemCursor(true)) return false;
                    MagUninitialize();
                    return true;
                }
                if (!MagInitialize()) return false;
                if (MagShowSystemCursor(false)) return true;
                MagUninitialize();
                return false;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }
        internal static StreamCursor ForWorker()
        {
            var name = Environment.GetEnvironmentVariable(Flag);
            System.Threading.EventWaitHandle marker = null;
            if (!String.IsNullOrEmpty(name))
            {
                try { System.Threading.EventWaitHandle.TryOpenExisting(name, out marker); }
                catch (UnauthorizedAccessException) { }
            }
            return new StreamCursor(marker, Change);
        }
        internal static bool RetryRestore(Func<bool> restore)
        {
            for (int i = 0; i < 3; ++i)
            {
                if (i > 0) Thread.Sleep(150);
                if (restore()) return true;
            }
            return false;
        }
        internal static int RunWorker(ProcessStartInfo info)
        {
            string name = @"Local\UUPrivacy.Cursor." + Guid.NewGuid().ToString("N");
            using (var marker = new System.Threading.EventWaitHandle(false,
                System.Threading.EventResetMode.ManualReset, name))
            {
                info.EnvironmentVariables[Flag] = name;
                using (var child = Process.Start(info))
                {
                    child.WaitForExit();
                    if (marker.WaitOne(0) && !RetryRestore(RestoreAfterExit)) Recovery.Log("cursor_restore_failed");
                    return child.ExitCode;
                }
            }
        }
        internal bool SetHidden(bool hide)
        {
            if (hide == hidden) return true;
            if (pending == null) return false;
            if (hide && !pending.Set()) return false;
            if (!setVisible(!hide))
            {
                if (hide) pending.Reset();
                return false;
            }
            hidden = hide;
            if (!hide) pending.Reset();
            return true;
        }
        public void Dispose()
        {
            SetHidden(false);
            if (pending != null) pending.Dispose();
        }
    }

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
                    code = StreamCursor.RunWorker(info);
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
