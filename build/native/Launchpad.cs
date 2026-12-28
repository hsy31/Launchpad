using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Launchpad
{
    static class Program
    {
        public const string BaseDir = @"D:\app-launcher";
        public const string Url = "http://127.0.0.1:8765/";
        const string MutexName = "Launchpad.App.SingleInstance";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HTCAPTION = 2;
        public const int WM_APP_SHOW = 0x8001;

        static void LogStartup(string msg)
        {
            try { File.AppendAllText(Path.Combine(BaseDir, "native.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + "\r\n"); } catch { }
        }

        // 通过 WMI 服务的 Win32_Process.Create 启动，最终进程属于 WmiPrvSE，而不是调用者所在的 Job Object。
        // 用于直接运行 exe/快捷方式时自动移交给独立的桌面进程，避免宿主退出时被连带结束。
        static uint SpawnDetachedProcess()
        {
            try
            {
                string cmd = "\"" + Application.ExecutablePath + "\" --detached --min";
                using (var cls = new ManagementClass("Win32_Process"))
                using (var inParams = cls.GetMethodParameters("Create"))
                {
                    inParams["CommandLine"] = cmd;
                    using (var outParams = cls.InvokeMethod("Create", inParams, null))
                    {
                        if (outParams == null) return 0;
                        uint ret = Convert.ToUInt32(outParams["ReturnValue"]);
                        if (ret == 0 && outParams["ProcessId"] != null)
                        {
                            uint pid = Convert.ToUInt32(outParams["ProcessId"]);
                            LogStartup("detach-to-wmi ok pid=" + pid);
                            return pid;
                        }
                        LogStartup("detach-to-wmi failed return=" + ret);
                    }
                }
            }
            catch (Exception ex) { LogStartup("detach-to-wmi err " + ex.GetType().Name + ": " + ex.Message); }
            return 0;
        }

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            bool detached = Array.IndexOf(args, "--detached") >= 0;
            bool created;
            using (var mutex = new Mutex(true, MutexName, out created))
            {
                // 自动移交时，旧进程可能在 WMI 新进程启动后才释放互斥量；稍等它退出。
                if (!created && detached)
                {
                    for (int i = 0; i < 80 && !created; i++)
                    {
                        Thread.Sleep(100);
                        try { created = mutex.WaitOne(0); }
                        catch (AbandonedMutexException) { created = true; }
                        if (created) break;
                        if (FindWindow(null, "启动台") != IntPtr.Zero) break;
                    }
                }

                if (!created)
                {
                    IntPtr h = FindWindow(null, "启动台");
                    if (h != IntPtr.Zero)
                    {
                        // 已在后台隐藏运行：让原进程自己弹出，而不是绕过它的自动隐藏状态。
                        SendMessage(h, WM_APP_SHOW, IntPtr.Zero, IntPtr.Zero);
                        SetForegroundWindow(h);
                    }
                    return;
                }

                // 没有现成实例、且不是由 WMI 移交的启动：先交给独立进程，自己只负责退出。
                if (!detached)
                {
                    if (SpawnDetachedProcess() != 0) return;
                    LogStartup("detach-to-wmi fallback in-process");
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }

        public static bool PortAlive()
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var ar = c.BeginConnect("127.0.0.1", 8765, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(400)) return false;
                    c.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        public static void EnsureServer()
        {
            if (PortAlive()) return;
            string node = @"C:\Program Files\nodejs\node.exe";
            if (!File.Exists(node)) return;
            try
            {
                var psi = new ProcessStartInfo(node, "server.js");
                psi.WorkingDirectory = BaseDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch { }

            for (int i = 0; i < 40; i++)
            {
                Thread.Sleep(150);
                if (PortAlive()) return;
            }
        }
    }

    class MainForm : Form
    {
        private Microsoft.Web.WebView2.WinForms.WebView2 web;
        readonly System.Windows.Forms.Timer hoverTimer = new System.Windows.Forms.Timer();
        readonly AutoHideModel dock = new AutoHideModel();
        readonly DockHintForm hint = new DockHintForm();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly System.Windows.Forms.Timer fgTimer = new System.Windows.Forms.Timer();
        bool pausedFullscreen;
        bool webPaused;
        bool idleMediaPaused;
        string lastDbgKey;
        TimerCallback animCb;
        uint animTimerId;
        string lastFgDesc = "";
        const int FullscreenTickMs = 1000;
        bool dockReady;
        DockMode lastMode = DockMode.Hidden;
        bool hintLogged;
        Rectangle dockBounds;
        const int IdleTickMs = 30;
        const int RevealTickMs = 8;
        bool revealActive;
        double revealStartedMs;
        Rectangle revealTarget;
        int revealSteps;
        double revealFromClip;
        bool retractActive;
        double retractStartedMs;
        Rectangle retractTarget;
        double retractFromScale = 1;
        double retractFromOpacity = 1;
        int retractSteps;
        bool regrowActive;
        double regrowStartedMs;
        Rectangle regrowTarget;
        double regrowFromScale = 1;
        double regrowFromOpacity = 1;
        int regrowSteps;
        double visualScale = 1;
        double visualOpacity = 1;
        double renderedClipHeight;

        public MainForm()
        {
            Text = "启动台";
            // 常驻后台：不在任务栏留按钮，平时完全隐藏，只保留屏幕顶部中间的鼠标感应。
            ShowInTaskbar = false;
            // 无边框：去掉系统白色标题栏和细边框，窗口控制改由页面右上角的玻璃按钮负责。
            FormBorderStyle = FormBorderStyle.None;
            // 150% 缩放的屏幕上，按 1520x980 直接摆会有一部分跑到屏幕左边外面去，所以先按工作区夹一下
            var wa = Screen.PrimaryScreen.WorkingArea;
            int maxW = Math.Max(640, wa.Width - 60), maxH = Math.Max(480, wa.Height - 60);
            ClientSize = new Size(Math.Min(1520, maxW), Math.Min(980, maxH));
            MinimumSize = new Size(Math.Min(960, maxW), Math.Min(640, maxH));
            StartPosition = FormStartPosition.Manual;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
            BackColor = Color.FromArgb(11, 14, 22);
            Load += (s, e) =>
            {
                var a = Screen.FromControl(this).WorkingArea;
                MaximizedBounds = a;
                int cw = Math.Min(Width, a.Width - 40), ch = Math.Min(Height, a.Height - 40);
                if (cw < Width || ch < Height) ClientSize = new Size(cw, ch);
                Location = new Point(a.Left + (a.Width - Width) / 2, a.Top + (a.Height - Height) / 2);
            };
            try { Icon = new Icon(Path.Combine(Program.BaseDir, @"icon\launchpad.ico")); }
            catch
            {
                try
                {
                    var asm = Assembly.GetExecutingAssembly();
                    using (var s = asm.GetManifestResourceStream("launchpad.ico"))
                        if (s != null) Icon = new Icon(s);
                }
                catch { }
            }

            web = new Microsoft.Web.WebView2.WinForms.WebView2();
            web.Dock = DockStyle.Fill;
            web.DefaultBackgroundColor = Color.FromArgb(11, 14, 22);
            Controls.Add(web);
            hoverTimer.Interval = IdleTickMs;
            hoverTimer.Tick += OnDockTick;
            fgTimer.Interval = FullscreenTickMs;
            fgTimer.Tick += OnForegroundTimer;

            Shown += async (s, e) =>
            {
                try
                {
                    // 先藏到后台再加载 WebView；首帧加载完也不会在屏幕中间闪一下。
                    Hide();
                    Log("boot hidden");
                    Program.EnsureServer();
                    Log("server ok=" + Program.PortAlive());
                    string userData = Path.Combine(Program.BaseDir, "profile-webview");
                    Directory.CreateDirectory(userData);
                    var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, userData);
                    Log("env ok");
                    await web.EnsureCoreWebView2Async(env);
                    Log("core ok");
                    web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                    web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                    web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                    web.CoreWebView2.Settings.IsZoomControlEnabled = true;
                    web.CoreWebView2.WebMessageReceived += OnWindowMessage;
                    web.CoreWebView2.NavigationCompleted += (s2, e2) => { idleMediaPaused = false; if (!Visible) PauseIdleMedia(); };
                    web.CoreWebView2.Navigate(Program.Url);
                    Log("navigated");
                    if (!dockReady)
                    {
                        dockBounds = CurrentDockBounds();
                        dock.Activate();
                        dockReady = true;
                        hoverTimer.Start();
                        fgTimer.Start();
                        Log("dock-ready hidden");
                        Log("fullscreen-watch start");
                    }
                }
                catch (Exception ex)
                {
                    Log("ERR " + ex.GetType().Name + ": " + ex.Message);
                    if (!dockReady)
                    {
                        try { TopMost = false; Show(); } catch { }
                    }
                }
            };
        }

        void OnWindowMessage(object sender, Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
        {
            string message;
            try { message = e.TryGetWebMessageAsString(); }
            catch { return; }
            Log("window " + message);
            switch (message)
            {
                case "window-drag":
                    if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                    Program.ReleaseCapture();
                    Program.SendMessage(Handle, Program.WM_NCLBUTTONDOWN, new IntPtr(Program.HTCAPTION), IntPtr.Zero);
                    break;
                case "window-minimize":
                    // 自动隐藏模式下，「最小化」就是收回顶部感应区，后台进程继续监听。
                    if (dockReady) RetireToDock("minimize");
                    else WindowState = FormWindowState.Minimized;
                    break;
                case "window-maximize":
                    if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                    else
                    {
                        MaximizedBounds = Screen.FromControl(this).WorkingArea;
                        WindowState = FormWindowState.Maximized;
                    }
                    break;
                case "window-close":
                    // 「关闭」只收起界面，不结束常驻进程：顶部感应、WebView 和后端都留着。
                    if (dockReady) RetireToDock("close");
                    else Close();
                    break;
            }
        }

        void RetireToDock(string reason)
        {
            dock.RequestHide();
            hint.Present(0, Screen.PrimaryScreen.WorkingArea);
            HideDockNow(reason);
            lastMode = DockMode.Hidden;
            hintLogged = false;
            Log("retire-to-dock reason=" + reason);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Program.WM_APP_SHOW)
            {
                if (pausedFullscreen)
                {
                    Log("dock-forced ignored (fullscreen-paused)");
                    m.Result = IntPtr.Zero;
                    return;
                }
                if (dockReady)
                {
                    dockBounds = CurrentDockBounds();
                    var wa = Screen.PrimaryScreen.WorkingArea;
                    dock.ForceShow(Cursor.Position, dockBounds);
                    hint.Present(0, wa);
                    ShowDock(dockBounds);
                    lastMode = DockMode.Shown;
                    hintLogged = false;
                    Log("dock-forced bounds=" + dockBounds);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        static Rectangle CurrentDockBounds()
        {
            var screen = Screen.PrimaryScreen;
            return DockPolicy.DockBounds(screen.Bounds, screen.WorkingArea);
        }

        void OnDockTick(object sender, EventArgs e)
        {
            if (!dockReady || !dock.Active) return;
            if (pausedFullscreen) return;
            var screen = Screen.PrimaryScreen;
            var wa = screen.WorkingArea;
            dockBounds = DockPolicy.DockBounds(screen.Bounds, wa);
            var cursor = Cursor.Position;
            // 显示时用真实窗口范围判断离开；整体缩放途中，只有当前缩成的那块界面才算命中区域。
            Rectangle hitBounds;
            if (retractActive || regrowActive)
            {
                var visible = VisualClientRect(Bounds, visualScale);
                hitBounds = new Rectangle(Bounds.X + visible.X, Bounds.Y + visible.Y, visible.Width, visible.Height);
            }
            else if (Visible && !revealActive) hitBounds = Bounds;
            else hitBounds = dockBounds;
            dock.Tick(cursor, hitBounds, wa, (long)clock.Elapsed.TotalMilliseconds);
            string dbgKey = "cursor=" + cursor + " mode=" + dock.Mode + " leaving=" + dock.Leaving + " vis=" + Visible + " rev=" + revealActive + " ret=" + retractActive + " reg=" + regrowActive + " hit=" + hitBounds;
            if (dbgKey != lastDbgKey) { lastDbgKey = dbgKey; Log("dbg " + dbgKey); }

            if (retractActive)
            {
                if (!Visible) retractActive = false;
                else if (dock.Mode == DockMode.Shown && !dock.Leaving)
                {
                    // 还没缩完鼠标又回到当前可见的那块界面：从当前大小整体反向长回去。
                    BeginDockRegrow();
                }
                else if (animTimerId == 0) StepDockRetract();
            }
            else if (regrowActive)
            {
                if (!Visible)
                {
                    regrowActive = false;
                    ResetDockVisual();
                }
                else if (dock.Mode == DockMode.Shown && dock.Leaving) BeginDockRetract();
                else if (dock.Mode != DockMode.Shown) HideDockNow();
                else if (animTimerId == 0) StepDockRegrow();
            }
            else if (dock.Mode == DockMode.Shown)
            {
                if (!Visible) BeginDockReveal(dockBounds);
                else if (dock.Leaving) BeginDockRetract();
                else if (revealActive && animTimerId == 0) StepDockReveal();
            }
            else if (Visible) HideDockNow();

            bool wantHint = dock.Mode == DockMode.Hint && dock.HintOpacity >= 0.018;
            hint.Present(wantHint ? dock.HintOpacity : 0, wa);
            if (wantHint != hintLogged)
            {
                hintLogged = wantHint;
                Log(wantHint ? "glow-show opacity=" + dock.HintOpacity.ToString("0.00") : "glow-hide");
            }
            if (dock.Mode != lastMode)
            {
                string from = lastMode.ToString();
                lastMode = dock.Mode;
                Log("dock-mode " + from + "->" + lastMode);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WinRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out WinRect rect);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder sb, int max);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

        static bool IsShellClass(string cls)
        {
            return cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" ||
                cls == "Windows.UI.Core.CoreWindow" || cls == "XamlExplorerHostIslandWindow" ||
                cls == "MultitaskingViewFrame" || cls == "ForegroundStaging" || cls == "TaskSwitcherWnd";
        }

        bool HasForeignFullscreenWindow()
        {
            bool found = false;
            uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            try
            {
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    try
                    {
                        if (!IsWindowVisible(h) || IsIconic(h)) return true;
                        uint pid;
                        GetWindowThreadProcessId(h, out pid);
                        if (pid == myPid) return true;
                        int cloaked = 0;
                        try { if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true; } catch { }
                        var sb2 = new System.Text.StringBuilder(256);
                        if (GetClassName(h, sb2, sb2.Capacity) > 0 && IsShellClass(sb2.ToString())) return true;
                        WinRect r;
                        if (!GetWindowRect(h, out r)) return true;
                        if (r.Right - r.Left < 400 || r.Bottom - r.Top < 300) return true;
                        var scr = Screen.FromHandle(h).Bounds;
                        if (r.Left <= scr.Left + 2 && r.Top <= scr.Top + 2 && r.Right >= scr.Right - 2 && r.Bottom >= scr.Bottom - 2)
                        {
                            found = true;
                            return false;
                        }
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        string DescribeForeground()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return "none";
                var sb = new System.Text.StringBuilder(256);
                GetClassName(fg, sb, sb.Capacity);
                WinRect r; GetWindowRect(fg, out r);
                int state = -1; try { SHQueryUserNotificationState(out state); } catch { }
                return "fg=" + fg + " class=" + sb.ToString() + " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + " state=" + state;
            }
            catch { return "err"; }
        }

        // 其他应用占满整屏（游戏、全屏视频/演示）时暂停：收起界面、停轮询、挂起 WebView2。
        bool IsOtherAppFullscreen()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                if (fg == Handle || fg == hint.Handle) return false;
                if (IsIconic(fg)) return false;
                int state;
                if (SHQueryUserNotificationState(out state) == 0 && (state == 2 || state == 3)) return true;
                var sb = new System.Text.StringBuilder(256);
                if (GetClassName(fg, sb, sb.Capacity) > 0)
                {
                    string cls = sb.ToString();
                    if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" ||
                        cls == "Windows.UI.Core.CoreWindow" || cls == "XamlExplorerHostIslandWindow" ||
                        cls == "MultitaskingViewFrame" || cls == "ForegroundStaging" || cls == "TaskSwitcherWnd") return false;
                }
                WinRect r;
                if (!GetWindowRect(fg, out r)) return false;
                var screen = Screen.FromHandle(fg).Bounds;
                if (r.Left <= screen.Left + 2 && r.Top <= screen.Top + 2 &&
                    r.Right >= screen.Right - 2 && r.Bottom >= screen.Bottom - 2) return true;
                return HasForeignFullscreenWindow();
            }
            catch { return false; }
        }

        void OnForegroundTimer(object sender, EventArgs e)
        {
            if (!dockReady) return;
            bool fs = IsOtherAppFullscreen();
            if (fs && !pausedFullscreen) EnterFullscreenPause();
            else if (!fs && pausedFullscreen) ExitFullscreenPause();
            if (!fs)
            {
                string d = DescribeForeground();
                if (d != lastFgDesc) { lastFgDesc = d; Log(d); }
            }
        }

        void EnterFullscreenPause()
        {
            pausedFullscreen = true;
            try { hoverTimer.Stop(); } catch { }
            RetireToDock("fullscreen");
            Log("fullscreen-pause enter");
            PauseWebView();
        }

        void ExitFullscreenPause()
        {
            pausedFullscreen = false;
            ResumeWebView();
            Log("fullscreen-pause exit");
            try
            {
                hoverTimer.Interval = IdleTickMs;
                hoverTimer.Start();
            }
            catch { }
        }

        async void PauseWebView()
        {
            try
            {
                if (web == null || web.CoreWebView2 == null) return;
                if (webPaused) return;
                webPaused = true;
                SetMemoryTarget(true);
                try
                {
                    await web.CoreWebView2.ExecuteScriptAsync(
                        "(function(){var s=document.getElementById('lp-fullscreen-pause');" +
                        "if(!s){s=document.createElement('style');s.id='lp-fullscreen-pause';" +
                        "s.textContent='*,*::before,*::after{animation-play-state:paused !important;transition:none !important;}';" +
                        "document.documentElement.appendChild(s);}" +
                        "var v=document.getElementById('bg-video');if(v){v.dataset.lpPaused='1';try{v.pause();}catch(e){}}})();");
                }
                catch { }
                try
                {
                    var f = web.GetType().GetField("_coreWebView2Controller", BindingFlags.NonPublic | BindingFlags.Instance);
                    var ctrl = f != null ? f.GetValue(web) as Microsoft.Web.WebView2.Core.CoreWebView2Controller : null;
                    if (ctrl != null) ctrl.IsVisible = false;
                }
                catch { }
                bool ok = await web.CoreWebView2.TrySuspendAsync();
                Log("webview-suspend ok=" + ok);
            }
            catch (Exception ex) { Log("webview-suspend err " + ex.GetType().Name); }
        }

        async void ResumeWebView()
        {
            try
            {
                if (web == null || web.CoreWebView2 == null) return;
                if (!webPaused) return;
                webPaused = false;
                SetMemoryTarget(false);
                try { web.CoreWebView2.Resume(); } catch { }
                try
                {
                    var f = web.GetType().GetField("_coreWebView2Controller", BindingFlags.NonPublic | BindingFlags.Instance);
                    var ctrl = f != null ? f.GetValue(web) as Microsoft.Web.WebView2.Core.CoreWebView2Controller : null;
                    if (ctrl != null) ctrl.IsVisible = true;
                }
                catch { }
                await web.CoreWebView2.ExecuteScriptAsync(
                    "(function(){var s=document.getElementById('lp-fullscreen-pause');if(s&&s.parentNode)s.parentNode.removeChild(s);})();");
                Log("webview-resume");
            }
            catch (Exception ex) { Log("webview-resume err " + ex.GetType().Name); }
        }

        async void PauseIdleMedia()
        {
            try
            {
                if (web == null || web.CoreWebView2 == null) return;
                if (webPaused || idleMediaPaused) return;
                idleMediaPaused = true;
                SetMemoryTarget(true);
                await web.CoreWebView2.ExecuteScriptAsync(
                    "(function(){document.documentElement.dataset.lpIdlePaused='1';" +
                    "var s=document.getElementById('lp-idle-pause');" +
                    "if(!s){s=document.createElement('style');s.id='lp-idle-pause';" +
                    "s.textContent='*,*::before,*::after{animation-play-state:paused !important;transition:none !important;}';" +
                    "document.documentElement.appendChild(s);}" +
                    "var v=document.getElementById('bg-video');if(v){v.dataset.lpPaused='1';try{v.pause();}catch(e){}}})();");
                Log("idle-media pause");
            }
            catch (Exception ex) { Log("idle-media pause err " + ex.GetType().Name); }
        }

        async void ResumeIdleMedia()
        {
            try
            {
                if (web == null || web.CoreWebView2 == null) return;
                if (!idleMediaPaused) return;
                idleMediaPaused = false;
                SetMemoryTarget(false);
                await web.CoreWebView2.ExecuteScriptAsync(
                    "(function(){delete document.documentElement.dataset.lpIdlePaused;" +
                    "var s=document.getElementById('lp-idle-pause');if(s&&s.parentNode)s.parentNode.removeChild(s);" +
                    "var v=document.getElementById('bg-video');if(v&&v.dataset.lpPaused){delete v.dataset.lpPaused;" +
                    "try{var p=v.play();if(p&&p.catch)p.catch(function(){});}catch(e){}}})();");
                Log("idle-media resume");
            }
            catch (Exception ex) { Log("idle-media resume err " + ex.GetType().Name); }
        }

        delegate void TimerCallback(uint id, uint msg, uint user, uint dw1, uint dw2);
        [DllImport("winmm.dll")] static extern uint timeSetEvent(uint uDelay, uint uResolution, TimerCallback lpTimeProc, uint dwUser, uint fuEvent);
        [DllImport("winmm.dll")] static extern uint timeKillEvent(uint uTimerID);

        void StartAnimTimer()
        {
            if (animTimerId != 0) return;
            try
            {
                if (animCb == null) animCb = new TimerCallback(OnAnimTimer);
                animTimerId = timeSetEvent(8, 1, animCb, 0, 1 | 0x100);
            }
            catch { animTimerId = 0; }
        }

        void StopAnimTimer()
        {
            if (animTimerId == 0) return;
            uint id = animTimerId;
            animTimerId = 0;
            try { timeKillEvent(id); } catch { }
        }

        void OnAnimTimer(uint id, uint msg, uint user, uint dw1, uint dw2)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((Action)AnimFrame);
            }
            catch { }
        }

        void AnimFrame()
        {
            if (!dockReady || pausedFullscreen) return;
            if (revealActive) StepDockReveal();
            else if (retractActive) StepDockRetract();
            else if (regrowActive) StepDockRegrow();
            if (!revealActive && !retractActive && !regrowActive) StopAnimTimer();
        }

        void SetMemoryTarget(bool low)
        {
            try
            {
                if (web == null || web.CoreWebView2 == null) return;
                web.CoreWebView2.MemoryUsageTargetLevel = low
                    ? Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Low
                    : Microsoft.Web.WebView2.Core.CoreWebView2MemoryUsageTargetLevel.Normal;
            }
            catch { }
        }

        // 从顶边的一条细缝展开，带回弹；不是把整扇窗突然 Visible=true。
        void BeginDockReveal(Rectangle bounds)
        {
            if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            revealActive = false;
            retractActive = false;
            regrowActive = false;
            ResetDockVisual();
            ResumeIdleMedia();
            Region = null;
            revealTarget = bounds;
            revealStartedMs = clock.Elapsed.TotalMilliseconds;
            revealSteps = 0;
            revealFromClip = 2;
            revealActive = true;
            StartAnimTimer();
            Bounds = bounds;
            TopMost = true;
            ApplyDockFrame(DockMotion.Evaluate(bounds, 0), bounds);
            hoverTimer.Interval = RevealTickMs;
            if (!Visible) Show();
            else BringToFront();
            Activate();
            Log("dock-reveal-start bounds=" + bounds);
        }

        void StepDockReveal()
        {
            double elapsed = clock.Elapsed.TotalMilliseconds - revealStartedMs;
            var frame = revealFromClip <= 2.0
                ? DockMotion.Evaluate(revealTarget, elapsed)
                : DockMotion.EvaluateResume(revealTarget, elapsed, revealFromClip);
            ApplyDockFrame(frame, revealTarget);
            revealSteps++;
            if (!frame.Complete) return;
            revealActive = false;
            StopAnimTimer();
            Region = null;
            hoverTimer.Interval = IdleTickMs;
            if (Bounds != revealTarget) Bounds = revealTarget;
            Log("dock-revealed bounds=" + revealTarget + " steps=" + revealSteps +
                " ms=" + ((int)elapsed));
        }

        void ApplyDockFrame(DockMotionFrame frame, Rectangle target)
        {
            var at = new Rectangle(target.X, target.Y + frame.OffsetY, target.Width, target.Height);
            if (Bounds != at) Bounds = at;
            renderedClipHeight = frame.ClipHeight;
            // 回弹时 progress 会略大于 1：页面已经完整露出，只让整窗轻轻向下再弹回。
            if (frame.ClipHeight >= target.Height) Region = null;
            else Region = new Region(new Rectangle(0, 0, target.Width, frame.ClipHeight));
        }

        // 离开时整块界面开始等比缩小，向顶部中心钻进去；不是只裁掉下边缘。
        void BeginDockRetract()
        {
            if (!Visible) return;
            bool wasRevealing = revealActive;
            bool wasRegrowing = regrowActive;
            revealActive = false;
            regrowActive = false;
            retractActive = true;
            StartAnimTimer();
            retractTarget = wasRegrowing ? regrowTarget : (wasRevealing ? revealTarget : Bounds);
            if (wasRevealing)
            {
                // 展开途中就离开：从当前已经露出的比例当缩放开端，视觉上连续地继续缩小。
                visualScale = Math.Max(DockMotion.RetractMinScale,
                    Math.Min(1.0, retractTarget.Height > 0 ? renderedClipHeight / (double)retractTarget.Height : 1.0));
                visualOpacity = 1;
                Bounds = retractTarget;
                Region = new Region(VisualClientRect(retractTarget, visualScale));
            }
            retractFromScale = visualScale;
            retractFromOpacity = visualOpacity;
            retractStartedMs = clock.Elapsed.TotalMilliseconds;
            retractSteps = 0;
            hoverTimer.Interval = RevealTickMs;
            if (wasRevealing) ApplyDockVisual(visualScale, 1);
            Log("dock-retract-start from-scale=" + retractFromScale.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) +
                " bounds=" + retractTarget);
        }

        void StepDockRetract()
        {
            double elapsed = clock.Elapsed.TotalMilliseconds - retractStartedMs;
            var frame = DockMotion.EvaluateRetract(retractTarget, elapsed, retractFromScale, retractFromOpacity);
            if (Bounds != retractTarget) Bounds = retractTarget;
            renderedClipHeight = frame.ClipHeight;
            ApplyDockVisual(frame.Scale, frame.Opacity);
            Region = new Region(VisualClientRect(retractTarget, frame.Scale));
            retractSteps++;
            if (!frame.Complete) return;
            Log("dock-retracted scale=" + frame.Scale.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) +
                " steps=" + retractSteps + " ms=" + ((int)elapsed));
            HideDockNow();
        }

        // 缩小途中鼠标回到当前可见区域：从此刻的大小和透明度反向放大，不跳到别的位置。
        void BeginDockRegrow()
        {
            retractActive = false;
            regrowActive = true;
            StartAnimTimer();
            regrowTarget = retractTarget;
            regrowFromScale = visualScale;
            regrowFromOpacity = visualOpacity;
            regrowStartedMs = clock.Elapsed.TotalMilliseconds;
            regrowSteps = 0;
            hoverTimer.Interval = RevealTickMs;
            Log("dock-regrow-start from-scale=" + regrowFromScale.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
        }

        void StepDockRegrow()
        {
            double elapsed = clock.Elapsed.TotalMilliseconds - regrowStartedMs;
            var frame = DockMotion.EvaluateRegrow(regrowTarget, elapsed, regrowFromScale, regrowFromOpacity);
            regrowSteps++;
            if (frame.Complete)
            {
                regrowActive = false;
                StopAnimTimer();
                ResetDockVisual();
                Region = null;
                if (Bounds != regrowTarget) Bounds = regrowTarget;
                renderedClipHeight = regrowTarget.Height;
                hoverTimer.Interval = IdleTickMs;
                Log("dock-regrown scale=1 steps=" + regrowSteps + " ms=" + ((int)elapsed));
                return;
            }
            renderedClipHeight = frame.ClipHeight;
            ApplyDockVisual(frame.Scale, frame.Opacity);
            Region = new Region(VisualClientRect(regrowTarget, frame.Scale));
        }

        // 整块页面用 CSS transform 等比缩放；窗口 Region 跟随同一尺寸，相当于把整个启动台做成缩略图。
        void ApplyDockVisual(double scale, double opacity)
        {
            visualScale = scale;
            visualOpacity = opacity;
            if (web == null || web.CoreWebView2 == null) return;
            string s = scale.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture);
            string o = opacity.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture);
            string script = "document.body.style.transformOrigin='50% 0';document.body.style.willChange='transform,opacity';" +
                "document.body.style.transform='scale(" + s + ")';document.body.style.opacity='" + o + "';";
            try { web.CoreWebView2.ExecuteScriptAsync(script); }
            catch { }
        }

        void ResetDockVisual()
        {
            visualScale = 1;
            visualOpacity = 1;
            if (web == null || web.CoreWebView2 == null) return;
            try
            {
                web.CoreWebView2.ExecuteScriptAsync(
                    "document.body.style.transform='none';document.body.style.opacity='';document.body.style.willChange='';");
            }
            catch { }
        }

        static Rectangle VisualClientRect(Rectangle target, double scale)
        {
            double s = Math.Max(0.001, Math.Min(1.0, scale));
            int w = Math.Max(1, Math.Min(target.Width, (int)Math.Round(target.Width * s)));
            int h = Math.Max(1, Math.Min(target.Height, (int)Math.Round(target.Height * s)));
            return new Rectangle((target.Width - w) / 2, 0, w, h);
        }

        void ShowDock(Rectangle bounds)
        {
            Log("showdock-enter visible=" + Visible + " cursor=" + Cursor.Position + " mode=" + dock.Mode + " bounds=" + bounds);
            if (!Visible)
            {
                BeginDockReveal(bounds);
                return;
            }
            revealActive = false;
            retractActive = false;
            regrowActive = false;
            ResetDockVisual();
            ResumeIdleMedia();
            hoverTimer.Interval = IdleTickMs;
            Region = null;
            if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            Bounds = bounds;
            renderedClipHeight = Bounds.Height;
            TopMost = true;
            BringToFront();
            Activate();
            Log("dock-shown bounds=" + bounds);
        }

        void HideDockNow(string reason = "cursor left")
        {
            revealActive = false;
            retractActive = false;
            regrowActive = false;
            StopAnimTimer();
            if (dock.Active) dock.RequestHide();
            hoverTimer.Interval = IdleTickMs;
            Region = null;
            renderedClipHeight = 0;
            hint.Present(0, Screen.PrimaryScreen.WorkingArea);
            if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            TopMost = false;
            Hide();
            ResetDockVisual();
            PauseIdleMedia();
            Log("dock-hidden (" + reason + ")");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Alt+F4、任务栏关闭等也统一收回顶部待机；只有系统关机/注销或初始化失败才真正退出。
            if (dockReady && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                RetireToDock("close");
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            hoverTimer.Stop();
            fgTimer.Stop();
            dockReady = false;
            dock.Deactivate();
            try { hint.Dispose(); } catch { }
            base.OnFormClosed(e);
        }

        static void Log(string msg)
        {
            try
            {
                File.AppendAllText(Path.Combine(Program.BaseDir, "native.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + msg + Environment.NewLine);
            }
            catch { }
        }
    }

    // 隐藏时只在鼠标靠近顶部中间才露出的细长微光条；不抢焦点、鼠标穿透、永远置顶。
    class DockHintForm : Form
    {
        const int HintWidth = 184;
        const int HintHeight = 14;

        public DockHintForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(HintWidth, HintHeight);
            BackColor = Color.FromArgb(10, 22, 34);
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
            using (var shape = RoundedRect(new RectangleF(0, 0, HintWidth, HintHeight), HintHeight / 2f))
                Region = new Region(shape);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 | 0x08000000 | 0x00000020; // TOOLWINDOW | NOACTIVATE | TRANSPARENT
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new RectangleF(0, 0, HintWidth, HintHeight);
            using (var shape = RoundedRect(area, HintHeight / 2f))
            using (var baseBrush = new LinearGradientBrush(area,
                Color.FromArgb(255, 9, 22, 35), Color.FromArgb(255, 27, 22, 45), 0f))
            {
                g.FillPath(baseBrush, shape);
            }

            using (var lineBrush = new LinearGradientBrush(new RectangleF(16, 0, HintWidth - 32, HintHeight),
                Color.FromArgb(0, 130, 231, 255), Color.FromArgb(0, 255, 191, 150), 0f))
            {
                lineBrush.InterpolationColors = new ColorBlend
                {
                    Colors = new[]
                    {
                        Color.FromArgb(0, 130, 231, 255),
                        Color.FromArgb(235, 132, 228, 255),
                        Color.FromArgb(255, 190, 165, 255),
                        Color.FromArgb(245, 255, 176, 144),
                        Color.FromArgb(0, 255, 204, 156)
                    },
                    Positions = new[] { 0f, 0.24f, 0.50f, 0.76f, 1f }
                };
                using (var pen = new Pen(lineBrush, 2.1f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 19f, HintHeight / 2f, HintWidth - 19f, HintHeight / 2f);
                }
            }
        }

        public void Present(double opacity, Rectangle workArea)
        {
            if (opacity < 0.018)
            {
                if (Visible) Hide();
                return;
            }
            var at = new Point(workArea.Left + (workArea.Width - HintWidth) / 2, workArea.Top + 12);
            if (Location != at) Location = at;
            Opacity = Math.Min(1.0, opacity);
            if (!Visible) Show();
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
