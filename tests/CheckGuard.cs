// Build with Recovery.cs, /define:GUARD_TEST /target:exe /main:UUPrivacy.GuardCheck.
// Exercises real guard processes with a headless worker. No desktop, settings
// or system cursor operations. All processes have finite test timeouts.
using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Threading;

namespace UUPrivacy
{
    static class GuardCheck
    {
        static string Exe { get { return Assembly.GetExecutingAssembly().Location; } }
        static readonly string Key = Environment.GetEnvironmentVariable("UU_TEST_RUN")
            ?? (@"Local\UU.Test." + Guid.NewGuid().ToString("N"));

        static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Environment.SetEnvironmentVariable("UU_TEST_RUN", Key);
                return Run();
            }
            using (var file = MemoryMappedFile.OpenExisting(Key))
            using (var s = file.CreateViewAccessor())
            using (var stop = EventWaitHandle.OpenExisting(Key + ".stop"))
            using (var crash = EventWaitHandle.OpenExisting(Key + ".crash"))
            {
                int pid = Process.GetCurrentProcess().Id;
                if (args[0] == "--watch-worker")
                {
                    s.Write(4, pid);
                    return new Recovery().Supervise(true, true);
                }
                if (args[0] == "--tray-worker")
                {
                    using (var cursor = StreamCursor.ForWorker())
                    {
                        GuardLease.StartMonitor();
                        s.Write(0, pid);
                        int result = WaitHandle.WaitAny(new WaitHandle[] { stop, crash }, 65000);
                        return result == 1 ? 70 : 0;
                    }
                }
                // Block the initial guard after start, before sending a beat.
                string name = Key + ".cursor";
                using (var marker = new EventWaitHandle(false, EventResetMode.ManualReset, name))
                using (var lease = new GuardLease(name, true))
                using (var resume = EventWaitHandle.OpenExisting(Key + ".resume"))
                {
                    var info = new ProcessStartInfo(Exe, "--tray-worker") { UseShellExecute = false };
                    info.EnvironmentVariables[StreamCursor.Flag] = name;
                    using (var worker = Process.Start(info))
                    {
                        if (!resume.WaitOne(40000)) return 2;
                        return lease.Watch(worker, marker, 1);
                    }
                }
            }
        }

        static void Require(bool condition, string label)
        {
            if (!condition) throw new Exception(label);
            Console.WriteLine("PASS: " + label);
        }

        static Process Next(MemoryMappedViewAccessor s, int offset, int previous, int seconds)
        {
            for (int i = 0; i < seconds * 10; ++i)
            {
                int pid = s.ReadInt32(offset);
                if (pid != 0 && pid != previous)
                {
                    var p = Process.GetProcessById(pid);
                    if (p.Handle == IntPtr.Zero || !String.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) throw new Exception("test path mismatch");
                    return p;
                }
                Thread.Sleep(100);
            }
            throw new TimeoutException("No new test process at offset " + offset);
        }

        static int Run()
        {
            using (var file = MemoryMappedFile.CreateNew(Key, 8))
            using (var s = file.CreateViewAccessor())
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, Key + ".stop"))
            using (var crash = new EventWaitHandle(false, EventResetMode.AutoReset, Key + ".crash"))
            using (var resume = new EventWaitHandle(false, EventResetMode.ManualReset, Key + ".resume"))
            using (var original = Process.Start(new ProcessStartInfo(Exe, "blocked") { UseShellExecute = false }))
            try
            {
                using (var worker = Next(s, 0, 0, 5))
                using (var guard = Next(s, 4, 0, 23))
                {
                    Thread.Sleep(1500);
                    resume.Set();
                    Require(original.WaitForExit(3000) && original.ExitCode == 0 && !guard.HasExited &&
                        !worker.HasExited && s.ReadInt32(0) == worker.Id, "hang takeover and stale guard retirement");
                    guard.Kill();
                    Require(guard.WaitForExit(3000), "test guard terminated");
                    using (var adopted = Next(s, 4, guard.Id, 26))
                    {
                        Thread.Sleep(1500);
                        Require(!adopted.HasExited && !worker.HasExited && s.ReadInt32(0) == worker.Id,
                                "second takeover preserves worker PID");
                        crash.Set();
                        Require(worker.WaitForExit(3000) && worker.ExitCode == 70, "unexpected worker exit");
                        using (var restarted = Next(s, 0, worker.Id, 9))
                        {
                            Thread.Sleep(1500);
                            Require(!adopted.HasExited && !restarted.HasExited && s.ReadInt32(0) == restarted.Id,
                                    "adopted guard restarts worker");
                            stop.Set();
                            Require(restarted.WaitForExit(3000) && adopted.WaitForExit(8000) &&
                                adopted.ExitCode == 0 && s.ReadInt32(0) == restarted.Id, "clean exit without restart");
                        }
                    }
                }
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
            finally { stop.Set(); resume.Set(); }
        }
    }
}
