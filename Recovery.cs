using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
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
        internal const string Flag = "UU_PRIVACY_CURSOR_GUARD";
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

        internal static bool RestoreAfterExit()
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
                using (var lease = new GuardLease(name, true))
                using (var child = Process.Start(info))
                    return lease.Watch(child, marker, 1);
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

    // One local, non-persistent mapping per worker. Only the worker changes
    // Owner, and only after the replacement has pinned its process handle.
    // An old supervisor must recheck ownership AFTER observing a worker exit.
    internal sealed class GuardLease : IDisposable
    {
        const int Owner = 0, Beat = 4, Ready = 8, Size = 12;
        const string Target = "UU_PRIVACY_GUARD_TARGET";
        readonly MemoryMappedFile file;
        readonly MemoryMappedViewAccessor state;
        readonly string name;

        internal GuardLease(string marker, bool create)
        {
            name = marker;
            file = create ? MemoryMappedFile.CreateNew(name + ".lease", Size)
                          : MemoryMappedFile.OpenExisting(name + ".lease", MemoryMappedFileRights.ReadWrite);
            state = file.CreateViewAccessor(0, Size);
            if (create) state.Write(Owner, 1);
        }

        public void Dispose() { state.Dispose(); file.Dispose(); }

        internal int Watch(Process worker, EventWaitHandle marker, int generation)
        {
            int beat = 0;
            while (state.ReadInt32(Owner) == generation)
            {
                state.Write(Beat, ++beat);
                if (!worker.WaitForExit(750)) continue;
                if (state.ReadInt32(Owner) != generation) break;
                if (marker.WaitOne(0) && !StreamCursor.RetryRestore(StreamCursor.RestoreAfterExit))
                    Recovery.Log("cursor_restore_failed");
                return worker.ExitCode;
            }
            return 0;
        }

        // Called only by the single-instance tray worker, never a preview.
        internal static void StartMonitor()
        {
            string name = Environment.GetEnvironmentVariable(StreamCursor.Flag);
            if (String.IsNullOrEmpty(name)) return;
            var thread = new Thread(delegate()
            {
                try
                {
                    using (var lease = new GuardLease(name, false)) lease.Monitor();
                }
                catch (Exception ex) { Recovery.Log("guard_monitor_failed " + ex.GetType().Name); }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        void Monitor()
        {
            int last = 0, missed = 0, generation = 1;
            var retries = new Recovery();
            var elapsed = Stopwatch.StartNew();
            using (var self = Process.GetCurrentProcess())
            {
                string identity = self.Id + ":" + self.StartTime.ToFileTimeUtc() + ":";
                while (!Recovery.ShuttingDown)
                {
                    Thread.Sleep(1000);
                    int beat = state.ReadInt32(Beat);
                    if (beat != last) { last = beat; missed = 0; continue; }
                    // Count successive misses, not wall time across sleep/resume.
                    if (++missed < 6) continue;
                    missed = 0;
                    int delay = retries.Delay(elapsed.ElapsedMilliseconds / 1000);
                    if (delay == 0) { Recovery.Log("guard_restart_limit"); Thread.Sleep(60000); continue; }
                    Recovery.Log("guard_heartbeat_lost retry_ms=" + delay);
                    Thread.Sleep(delay);
                    if (Recovery.ShuttingDown || state.ReadInt32(Beat) != last) continue;
                    var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--watch-worker")
                        { UseShellExecute = false };
                    info.EnvironmentVariables[Target] = identity + (++generation);
                    try
                    {
                        using (var replacement = Process.Start(info))
                        {
                            for (int i = 0; i < 50 && !replacement.WaitForExit(100); ++i)
                            {
                                if (state.ReadInt32(Ready) != generation) continue;
                                if (Recovery.ShuttingDown || state.ReadInt32(Beat) != last) break;
                                state.Write(Owner, generation);
                                Recovery.Log("guard_replaced");
                                break;
                            }
                        }
                    }
                    catch (System.ComponentModel.Win32Exception ex) { Recovery.Log("guard_launch_failed code=" + ex.NativeErrorCode); }
                }
            }
        }

        internal static int Attach()
        {
            string name = Environment.GetEnvironmentVariable(StreamCursor.Flag);
            string[] target = (Environment.GetEnvironmentVariable(Target) ?? "").Split(':');
            int pid, generation;
            long started;
            if (String.IsNullOrEmpty(name) || target.Length != 3 || !Int32.TryParse(target[0], out pid)
                || !Int64.TryParse(target[1], out started) || !Int32.TryParse(target[2], out generation)
                || generation < 2) return 0;
            try
            {
                using (var worker = Process.GetProcessById(pid))
                using (var marker = EventWaitHandle.OpenExisting(name))
                using (var lease = new GuardLease(name, false))
                {
                    if (worker.Handle == IntPtr.Zero || worker.StartTime.ToFileTimeUtc() != started ||
                        !String.Equals(worker.MainModule.FileName, Assembly.GetExecutingAssembly().Location,
                            StringComparison.OrdinalIgnoreCase)) return 0;
                    // A late candidate cannot claim a newer handoff.
                    for (int i = 0; i < 100; ++i)
                    {
                        int owner = lease.state.ReadInt32(Owner);
                        if (owner == generation) return lease.Watch(worker, marker, generation);
                        if (owner > generation) return 0;
                        if (i == 0) lease.state.Write(Ready, generation);
                        Thread.Sleep(100);
                    }
                    if (lease.state.ReadInt32(Owner) == generation)
                        return lease.Watch(worker, marker, generation);
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.ComponentModel.Win32Exception ex) { Recovery.Log("guard_attach_failed code=" + ex.NativeErrorCode); }
            return 0;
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
#if GUARD_TEST
                Console.WriteLine(message);
#else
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
#endif
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal int Supervise(bool tray, bool attach = false)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            while (!Recovery.ShuttingDown)
            {
                int code;
                try
                {
                    var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                        tray ? "--tray-worker --tray" : "--tray-worker") { UseShellExecute = false };
                    code = attach ? GuardLease.Attach() : StreamCursor.RunWorker(info);
                    attach = false;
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
