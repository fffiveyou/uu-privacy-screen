// Manual, foreground-only UU compatibility check, compiled separately.
// csc /target:winexe /platform:x64 /codepage:65001 tests\CheckInputSource.cs
// Run once per controller with UU connected. Never enter a password here.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UUPrivacy.Tests
{
    sealed class CheckInputSource : Form
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Registration { public ushort page, usage; public uint flags; public IntPtr window; }
        [StructLayout(LayoutKind.Sequential)]
        struct Header { public uint type, size; public IntPtr device, parameter; }
        [StructLayout(LayoutKind.Sequential)]
        struct Source { public uint type, origin; }

        [DllImport("user32.dll")]
        static extern bool RegisterRawInputDevices(Registration[] devices, uint count, uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr raw, uint command, out Header header, ref uint size, uint headerSize);
        [DllImport("user32.dll")]
        static extern bool GetCurrentInputMessageSource(out Source source);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        sealed class Sample
        {
            internal IntPtr device;
            internal int raw, hardware, injected, other, spaces, returns;
            internal bool mixed, extra;
            internal void ObserveDevice(IntPtr id)
            {
                ++raw;
                if (id == IntPtr.Zero || (device != IntPtr.Zero && device != id)) mixed = true;
                device = id;
            }
            internal bool Complete
            {
                get { return !extra && ((spaces == 2 && returns == 0) || (returns == 2 && spaces == 0)); }
            }
            internal bool SingleDevice { get { return Complete && raw == 4 && !mixed && device != IntPtr.Zero; } }
            internal string Summary()
            {
                return String.Format("空格 {0}   回车 {1}    硬件标记 {2}   注入标记 {3}   其他 {4}   设备消息 {5}",
                    spaces, returns, hardware, injected, other, raw);
            }
            internal static string Compare(Sample local, Sample remote)
            {
                if (!local.Complete || !local.SingleDevice) return "本机样本不足或设备不稳定，请只测一种键，轻按两次。";
                if (remote.spaces + remote.returns == 0) return "远端未收到按键，无法比较。请改用回车，两端各轻按两次。";
                if (!remote.Complete || remote.returns != local.returns)
                    return "请两端测同一种键，各轻按两次，松开后再比较。";
                if (!remote.SingleDevice) return "远端缺少稳定设备标记，不能据此启用唤醒。";
                return local.device == remote.device ? "两端共用设备标记，无法分离。"
                    : "本次设备标记不同。请重连复测，仍需单独验证焦点和按键传递。";
            }
        }

        readonly Label localResult = new Label(), remoteResult = new Label(), status = new Label();
        Sample local, remote, active;
        bool available;

        protected override bool ShowWithoutActivation { get { return true; } }

        CheckInputSource()
        {
            Text = "UU  ·  单键对照";
            Font = new Font("Microsoft YaHei UI", 10);
            BackColor = Color.FromArgb(242, 246, 249);
            ForeColor = Color.FromArgb(24, 45, 65);
            ClientSize = new Size(632, 354);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Place(new Label(), "每轮只测一种键。先测回车，本机和远端各轻按两次，松开后点下一步。", 20, 18, 598);
            Place(new Label(), "只在本窗口前台统计，不保存输入。请勿输入密码。空格可另开一轮测试。", 20, 60, 598);
            Place(localResult, "本机  ·  等待开始", 20, 101, 584);
            Place(remoteResult, "远端  ·  等待开始", 20, 143, 584);
            Place(status, "先用实体键盘，再用手机或另一台电脑。", 20, 198, 580);
            ActionButton("1   本机开始 / 重测", 20, delegate {
                local = active = new Sample(); remote = null; RefreshCounts();
                status.Text = "本机轻按两次回车，或另选空格。只测一种键。";
            });
            ActionButton("2   远端开始 / 重测", 218, delegate {
                if (local == null || !local.Complete) { status.Text = "请重新开始本机测试，只轻按两次同一种键。"; return; }
                remote = active = new Sample(); RefreshCounts();
                status.Text = "请在 UU 控制端轻按两次同一个键。";
            });
            ActionButton("3   结束并比较", 416, delegate {
                if (remote == null || local == null) return;
                active = null; status.Text = Sample.Compare(local, remote);
            });
            Deactivate += delegate {
                if (active == null) return;
                if (active.Complete)
                {
                    active = null;
                    status.Text = "本组已暂停。请继续下一步或点结束并比较。";
                    return;
                }
                if (active == local) local = null;
                else remote = null;
                active = null; RefreshCounts(); status.Text = "焦点已离开，本组已取消。";
            };
        }
        void Place(Label item, string text, int left, int top, int width)
        {
            item.Text = text; item.SetBounds(left, top, width, 38); Controls.Add(item);
        }
        void ActionButton(string text, int x, Action action)
        {
            var item = new Label { TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand,
                ForeColor = Color.White, BackColor = Color.FromArgb(0, 116, 106) };
            Place(item, text, x, 282, 180);
            item.Click += delegate { if (available) action(); };
        }
        void RefreshCounts()
        {
            localResult.Text = "本机  ·  " + (local == null ? "等待开始" : local.Summary());
            remoteResult.Text = "远端  ·  " + (remote == null ? "等待开始" : remote.Summary());
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // No INPUTSINK, hooks, legacy message suppression or device paths.
            available = RegisterRawInputDevices(new[] { new Registration { page = 1, usage = 6, window = Handle } },
                1, (uint)Marshal.SizeOf(typeof(Registration)));
            if (!available) status.Text = "当前环境无法读取设备标记，测试已停用。";
        }
        protected override void WndProc(ref Message m)
        {
            if (active != null && GetForegroundWindow() == Handle)
            {
                if (m.Msg == 0x00FF && m.WParam == IntPtr.Zero)
                {
                    // RID_HEADER reads only the device header, never the key data.
                    Header header;
                    uint size = (uint)Marshal.SizeOf(typeof(Header));
                    if (GetRawInputData(m.LParam, 0x10000005, out header, ref size, size) == size && header.type == 1)
                        active.ObserveDevice(header.device);
                    else active.mixed = true;
                    RefreshCounts();
                }
                if (m.Msg == 0x0100)
                {
                    if ((m.LParam.ToInt64() & 0x40000000) != 0 ||
                        (m.WParam.ToInt32() != 32 && m.WParam.ToInt32() != 13)) active.extra = true;
                    else
                    {
                        if (m.WParam.ToInt32() == 32) ++active.spaces;
                        else ++active.returns;
                        Source s;
                        if (!GetCurrentInputMessageSource(out s) || s.type != 1) ++active.other;
                        else if (s.origin == 1) ++active.hardware;
                        else if (s.origin == 2) ++active.injected;
                        else ++active.other;
                    }
                    RefreshCounts();
                    if (active.extra || (active.spaces > 0 && active.returns > 0) || active.spaces + active.returns > 2)
                        status.Text = "请重新开始本组，只轻按两次同一种键。";
                    else if (active.Complete) status.Text = active == local
                        ? "本机已收到两次。松开后点「2 远端开始」。"
                        : "远端已收到两次。松开后点「3 结束并比较」。";
                }
            }
            base.WndProc(ref m);
        }
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.Run(new CheckInputSource());
        }
    }
}
