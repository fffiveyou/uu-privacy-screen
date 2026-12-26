using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UUPrivacy
{
    internal enum Link { Unknown, Offline, Streaming }

    // NVML identifies the process that owns an active encoder session, including
    // while a static desktop is displayed. No frame or endpoint is read.
    internal sealed class HostProbe
    {
        const string Library = "nvml.dll";
        [StructLayout(LayoutKind.Sequential)]
        struct EncoderSession
        {
            public uint Id, Pid, VirtualGpu, Codec, Width, Height, Fps, Latency;
        }
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlInit_v2();
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlShutdown();
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetCount_v2(out uint count);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetEncoderSessions(IntPtr device, ref uint count, [Out] EncoderSession[] sessions);

        internal Link Read()
        {
            try
            {
                var hosts = new HashSet<uint>();
                using (var self = Process.GetCurrentProcess())
                {
                    foreach (var process in Process.GetProcessesByName("GameViewerServer"))
                    using (process)
                        if (process.SessionId == self.SessionId) hosts.Add((uint)process.Id);
                }
                if (hosts.Count == 0) return Link.Offline;
                if (nvmlInit_v2() != 0) return Link.Unknown;
                try
                {
                    uint count;
                    if (nvmlDeviceGetCount_v2(out count) != 0 || count == 0) return Link.Unknown;
                    var result = Link.Offline;
                    for (uint i = 0; i < count; i++)
                    {
                        IntPtr device;
                        if (nvmlDeviceGetHandleByIndex_v2(i, out device) != 0) { result = Link.Unknown; continue; }
                        var deviceState = ReadDevice(device, hosts);
                        if (deviceState == Link.Streaming) return deviceState;
                        if (deviceState == Link.Unknown) result = Link.Unknown;
                    }
                    return result;
                }
                finally { nvmlShutdown(); }
            }
            catch (Exception) { return Link.Unknown; }
        }
        static Link ReadDevice(IntPtr device, HashSet<uint> hosts)
        {
            uint n = 0;
            int rc = nvmlDeviceGetEncoderSessions(device, ref n, null);
            if (rc != 0 && rc != 7) return Link.Unknown;
            if (n == 0) return Link.Offline;
            for (int i = 0; i < 3 && n <= 4096; i++)
            {
                var sessions = new EncoderSession[n];
                rc = nvmlDeviceGetEncoderSessions(device, ref n, sessions);
                if (rc == 7) continue; // sessions changed between the size and data calls
                if (rc != 0 || n > sessions.Length) return Link.Unknown;
                for (int j = 0; j < n; j++)
                    if (hosts.Contains(sessions[j].Pid)) return Link.Streaming;
                return Link.Offline;
            }
            return Link.Unknown;
        }
    }

    internal sealed class Reminder
    {
        internal bool InSession { get; private set; }
        internal bool Handled { get; private set; }
        long started;
        int offlineSamples;

        internal void Choose() { if (InSession) Handled = true; }

        internal void Activated(bool preview)
        {
            if (!preview) Choose();
        }

        internal static long Remaining(long deadlineMs, long nowMs)
        {
            return Math.Max(0L, deadlineMs - nowMs + 999L) / 1000L;
        }

        internal bool Update(Link state, long seconds, bool covered)
        {
            if (state == Link.Offline)
            {
                if (++offlineSamples >= 2) { InSession = false; Handled = false; }
                return false;
            }
            offlineSamples = 0;
            if (state == Link.Unknown) return false;
            if (!InSession) { InSession = true; started = seconds; }
            if (covered) Handled = true;
            return !Handled && seconds - started >= 180;
        }
    }
}
