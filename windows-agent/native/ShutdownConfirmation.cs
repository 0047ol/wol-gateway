using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WolPC {
    // The service owns the deadline. A user process can only answer its own prompt.
    internal static class ShutdownConfirmation {
        internal const int Cancel = 43101, Now = 43102, MaxSeconds = 600;
        internal static int Remaining(int deadline) { return unchecked(deadline - Environment.TickCount); }

        internal static int Show(int deadline) {
            if(Remaining(deadline) <= 0 || Remaining(deadline) > MaxSeconds * 1000) return 0;
            Application.EnableVisualStyles();
            using(var form = new Form())
            using(var timer = new System.Windows.Forms.Timer()) {
                form.Text = "WOL关机服务";
                form.Font = SystemFonts.MessageBoxFont;
                form.AutoScaleMode = AutoScaleMode.Font;
                form.StartPosition = FormStartPosition.CenterScreen;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.ControlBox = false;
                form.TopMost = true;
                form.ClientSize = new Size(362, 138);
                var message = new Label { Bounds = new Rectangle(20, 18, 325, 52) };
                var cancel = new Button { Text = "取消关机", Bounds = new Rectangle(136, 88, 96, 32), TabIndex = 0 };
                var now = new Button { Text = "立即关机", Bounds = new Rectangle(242, 88, 96, 32), TabIndex = 1 };
                int result = 0;
                cancel.Click += delegate { result = Cancel; form.Close(); };
                now.Click += delegate { result = Now; form.Close(); };
                form.Controls.AddRange(new Control[] { message, cancel, now });
                form.CancelButton = cancel;
                Action refresh = delegate {
                    int ms = Remaining(deadline);
                    if(ms <= 0) { form.Close(); return; }
                    message.Text = "已收到远程关机请求。\r\n此电脑将在 " + ((ms + 999) / 1000) + " 秒后自动关机，请保存工作。";
                };
                form.Shown += delegate { cancel.Focus(); refresh(); };
                timer.Interval = 150;
                timer.Tick += delegate { refresh(); };
                timer.Start();
                form.ShowDialog();
                return result;
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct Session { public int id; public IntPtr station; public int state; }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct Startup {
            public int cb; public string reserved, desktop, title; public int x,y,width,height,cols,rows,fill,flags;
            public short show, reservedSize; public IntPtr reservedPtr,input,output,error;
        }
        [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr process, thread; public int pid, tid; }
        [DllImport("wtsapi32.dll", CharSet=CharSet.Unicode)] static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr buffer, out int count);
        [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr memory);
        [DllImport("wtsapi32.dll")] static extern bool WTSQueryUserToken(int session, out IntPtr token);
        [DllImport("userenv.dll")] static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);
        [DllImport("userenv.dll")] static extern bool DestroyEnvironmentBlock(IntPtr environment);
        [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool CreateProcessAsUser(IntPtr token, string exe, StringBuilder args, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string cwd, ref Startup si, out ProcessInfo pi);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int code);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr process, int code);

        static void OpenActive(Dictionary<int,IntPtr> windows, int deadline) {
            IntPtr buffer; int count;
            if(!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out buffer, out count)) return;
            try {
                for(int i=0; i<count; i++) {
                    var session = (Session)Marshal.PtrToStructure(IntPtr.Add(buffer,i*Marshal.SizeOf(typeof(Session))),typeof(Session));
                    if(session.state != 0 || session.id == 0 || windows.ContainsKey(session.id)) continue;
                    IntPtr token, env = IntPtr.Zero;
                    if(!WTSQueryUserToken(session.id, out token)) continue; // logon screen
                    try {
                        if(!CreateEnvironmentBlock(out env,token,false)) continue;
                        var si = new Startup { cb=Marshal.SizeOf(typeof(Startup)), desktop=@"winsta0\default" };
                        string exe = Platform.InstalledExe;
                        var args = new StringBuilder("\"" + exe + "\" --shutdown-prompt " + deadline.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        ProcessInfo pi;
                        if(CreateProcessAsUser(token,exe,args,IntPtr.Zero,IntPtr.Zero,false,0x400,env,Path.GetDirectoryName(exe),ref si,out pi)) {
                            CloseHandle(pi.thread); windows.Add(session.id,pi.process);
                        } else LocalLog.Write("shutdown_prompt_launch_error=" + Marshal.GetLastWin32Error());
                    } finally { if(env != IntPtr.Zero) DestroyEnvironmentBlock(env); CloseHandle(token); }
                }
            } finally { WTSFreeMemory(buffer); }
        }

        internal static bool WaitForDecision(int deadline, WaitHandle stop) {
            return WaitForDecision(deadline,stop,OpenActive);
        }
        internal static bool WaitForDecision(int deadline, WaitHandle stop, Action<Dictionary<int,IntPtr>,int> openActive) {
            var windows = new Dictionary<int,IntPtr>();
            int nextScan = Environment.TickCount;
            try {
                while(!stop.WaitOne(0)) {
                    foreach(int session in new List<int>(windows.Keys)) {
                        int code;
                        if(!GetExitCodeProcess(windows[session],out code) || code == 259) continue;
                        CloseHandle(windows[session]); windows.Remove(session);
                        if(code == Cancel || code == Now) return code == Now;
                    }
                    if(Remaining(deadline) <= 0) return true;
                    if(Remaining(nextScan) <= 0) {
                        openActive(windows,deadline);
                        nextScan = unchecked(Environment.TickCount + 1000);
                    }
                    stop.WaitOne(Math.Min(100,Math.Max(0,Remaining(deadline))));
                }
                return false;
            } finally {
                foreach(IntPtr window in windows.Values) { TerminateProcess(window,0); CloseHandle(window); }
            }
        }
    }
}
