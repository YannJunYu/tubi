using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

[assembly: AssemblyTitle("图比")]
[assembly: AssemblyDescription("图比 v1.8.1 · 图片查看与滑动对比")]
[assembly: AssemblyProduct("图比")]
[assembly: AssemblyCompany("图比")]
[assembly: AssemblyCopyright("Copyright © 2026 图比")]
[assembly: AssemblyVersion("1.8.1.0")]
[assembly: AssemblyFileVersion("1.8.1.0")]
[assembly: AssemblyInformationalVersion("v1.8.1")]

namespace TubiCompare
{
    // 入口类：不直接引用 WebView2 类型，先把内嵌的托管 DLL 注册到程序集解析事件，再启动界面
    internal static class Entry
    {
        [STAThread]
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += OnResolve;
            Program.Run(args);
        }

        private static Assembly OnResolve(object sender, ResolveEventArgs e)
        {
            try
            {
                string simple = new AssemblyName(e.Name).Name;
                string res = null;
                if (simple == "Microsoft.Web.WebView2.Core") res = "app/deps/core.dll";
                else if (simple == "Microsoft.Web.WebView2.WinForms") res = "app/deps/winforms.dll";
                if (res == null) return null;
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res))
                {
                    if (s == null) return null;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        return Assembly.Load(ms.ToArray());
                    }
                }
            }
            catch { return null; }
        }
    }

    internal static class Program
    {
        public const string AppName = "图比";
        public const string AppVersion = "1.8.1";
        public const string WindowTitle = "图比 v1.8.1";
        internal const string SingleInstanceName = "TubiCompare.Desktop.SingleInstance";
        internal const string PipeName = "TubiCompare.OpenFile";
        internal static string InitialFilePath = null;
        internal static string RestartPath = null;


        internal static string LocalRoot
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TubiCompare");
            }
        }

        internal static void Log(string msg)
        {
            try
            {
                if (!Directory.Exists(LocalRoot)) Directory.CreateDirectory(LocalRoot);
                File.AppendAllText(Path.Combine(LocalRoot, "startup.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\r\n");
            }
            catch { }
        }

        internal static void Run(string[] args)
        {
            string initial = FindImageArg(args);
            try { if (!Directory.Exists(LocalRoot)) Directory.CreateDirectory(LocalRoot); File.AppendAllText(Path.Combine(LocalRoot, "startup.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " === new window process ===\r\n"); } catch { }
            Log("run start, version=" + AppVersion + ", clr=" + Environment.Version + ", initial=" + (initial ?? ""));
            // 允许多窗口同时运行：每次启动都是独立进程与窗口，各自处理自己的命令行图片参数
            Program.InitialFilePath = initial;
            CleanupOldExe();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            Application.Run(new MainForm());

            // 自动更新后重启：等当前窗口进程退出后启动新版本
            string restart = Program.RestartPath;
            Program.RestartPath = null;
            if (!string.IsNullOrEmpty(restart))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(restart);
                    psi.WorkingDirectory = Path.GetDirectoryName(restart);
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("更新已下载，但自动重启失败：\r\n" + ex.Message + "\r\n\r\n请手动打开：" + restart,
                        WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        internal static string CurrentExePath()
        {
            try
            {
                string p = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.IsNullOrEmpty(p)) return p;
            }
            catch { }
            try { return Assembly.GetExecutingAssembly().Location; } catch { return ""; }
        }

        private static void CleanupOldExe()
        {
            try
            {
                string cur = CurrentExePath();
                if (string.IsNullOrEmpty(cur)) return;
                string old = cur + ".old";
                if (File.Exists(old))
                {
                    try { File.Delete(old); } catch { }
                }
            }
            catch { }
        }

        private static string FindImageArg(string[] args)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.IsNullOrEmpty(a)) continue;
                if (a.StartsWith("-", StringComparison.Ordinal)) continue;
                try
                {
                    string p = a.Trim().Trim('"');
                    if (!File.Exists(p)) continue;
                    string ext = Path.GetExtension(p).ToLowerInvariant();
                    if (IsImageExt(ext)) return Path.GetFullPath(p);
                }
                catch { }
            }
            return null;
        }

        internal static bool IsImageExt(string ext)
        {
            switch (ext)
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".webp":
                case ".gif":
                case ".bmp":
                case ".avif":
                case ".svg":
                case ".ico":
                    return true;
            }
            return false;
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            MessageBox.Show("程序遇到了一点问题：\r\n" + e.Exception.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        internal static byte[] ReadResource(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) throw new InvalidOperationException("缺少内置资源：" + name);
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        internal static void WriteIfChanged(string path, byte[] data)
        {
            try
            {
                if (File.Exists(path))
                {
                    byte[] cur = File.ReadAllBytes(path);
                    if (cur.Length == data.Length)
                    {
                        bool same = true;
                        for (int i = 0; i < data.Length; i++)
                        {
                            if (cur[i] != data[i]) { same = false; break; }
                        }
                        if (same) return;
                    }
                }
            }
            catch { }

            string dir = Path.GetDirectoryName(path);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(tmp, data);
            try
            {
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            catch
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                try
                {
                    if (File.Exists(tmp)) File.Move(tmp, path);
                }
                catch
                {
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch { }
                }
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly List<string> pendingOpen = new List<string>();
        private bool pageReady;
        private WebView2 web;
        private readonly Label splash;
        private bool isFullScreen;
        private FormBorderStyle savedBorder;
        private FormWindowState savedState;
        private Rectangle savedBounds;
        private TitleBarPanel captionBar;
        private bool isDarkSkin = true;
        private int lastMenuCssRight = 138;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        public MainForm()
        {
            if (!string.IsNullOrEmpty(Program.InitialFilePath)) pendingOpen.Add(Program.InitialFilePath);
            Text = Program.WindowTitle;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(11, 13, 18);
            ForeColor = Color.FromArgb(238, 241, 247);
            MinimumSize = new Size(900, 580);

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int w = Math.Min(1220, Math.Max(900, wa.Width - 40));
            int h = Math.Min(720, Math.Max(580, wa.Height - 40));
            Size = new Size(w, h);

            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app/app.ico"))
                {
                    if (s != null) Icon = new Icon(s);
                }
            }
            catch { }

            splash = new Label();
            splash.Dock = DockStyle.Fill;
            splash.TextAlign = ContentAlignment.MiddleCenter;
            splash.ForeColor = Color.FromArgb(143, 152, 173);
            splash.BackColor = BackColor;
            splash.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular);
            splash.Text = "正在打开 图比 …";
            splash.UseMnemonic = false;

            web = new WebView2();
            web.Dock = DockStyle.None;
            web.DefaultBackgroundColor = Color.FromArgb(11, 13, 18);
            web.AllowExternalDrop = true;

            captionBar = new TitleBarPanel(this);
            captionBar.Title = Text;

            Controls.Add(web);
            Controls.Add(splash);
            Controls.Add(captionBar);
            captionBar.BringToFront();
            splash.Dock = DockStyle.None;
            LayoutContent();
            Load += OnFormLoad;
            FormClosed += delegate
            {
                if (captionBar != null) { try { captionBar.Dispose(); } catch { } captionBar = null; }
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTitleBarTheme(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { LayoutContent(); if (captionBar != null) captionBar.Invalidate(); } catch { }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            try { if (captionBar != null) { captionBar.Active = true; captionBar.Invalidate(); } } catch { }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            try { if (captionBar != null) { captionBar.Active = false; captionBar.Invalidate(); } } catch { }
        }

        // 让已运行的主窗口打开外部传入的图片（命令行参数 / 双击关联文件 / 命名管道）
        public void OpenExternalFile(string path)
        {
            if (string.IsNullOrEmpty(path) || IsDisposed) return;
            pendingOpen.Add(path);
            try
            {
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
            }
            catch { }
            FlushPendingOpen();
        }

        private void FlushPendingOpen()
        {
            if (!pageReady || !navigatedOk) return;
            while (pendingOpen.Count > 0)
            {
                string p = pendingOpen[0];
                pendingOpen.RemoveAt(0);
                Program.Log("open external: " + p);
                PostToPage("openpath:" + p);
            }
        }

        // 页面切换黑色 / 白色皮肤时，同步窗口标题栏与窗体底色
        private void ApplyTitleBarTheme(bool dark)
        {
            isDarkSkin = dark;
            try
            {
                int v = dark ? 1 : 0;
                int hr = DwmSetWindowAttribute(Handle, 20, ref v, 4);
                if (hr != 0) DwmSetWindowAttribute(Handle, 19, ref v, 4);
            }
            catch { }
            try
            {
                Color bg = dark ? Color.FromArgb(11, 13, 18) : Color.FromArgb(243, 244, 247);
                Color fg = dark ? Color.FromArgb(143, 152, 173) : Color.FromArgb(93, 103, 121);
                BackColor = bg;
                ForeColor = dark ? Color.FromArgb(238, 241, 247) : Color.FromArgb(23, 32, 51);
                if (splash != null) { splash.BackColor = bg; splash.ForeColor = fg; }
                if (web != null) { web.DefaultBackgroundColor = bg; }
            }
            catch { }
            try
            {
                if (captionBar != null)
                {
                    captionBar.Dark = dark;
                    captionBar.Invalidate();
                }
            }
            catch { }
        }

        private string appDirPath;
        private bool fellBackToSafeMode;
        private bool navigatedOk;

        private async void OnFormLoad(object sender, EventArgs e)
        {
            try
            {
                Program.Log("load start");
                // WebView2Loader 以资源形式内嵌，运行时释放到本机缓存目录后加载，保证单个 exe 即可运行
                string loaderDir = Path.Combine(Program.LocalRoot, "Runtime", "WebView2Loader", "x64");
                string loaderPath = Path.Combine(loaderDir, "WebView2Loader.dll");
                Program.WriteIfChanged(loaderPath, Program.ReadResource("app/loader/WebView2Loader.dll"));
                CoreWebView2Environment.SetLoaderDllFolderPath(loaderDir);
                Program.Log("loader ready: " + loaderPath);

                // 界面 HTML 同样内嵌，按版本释放
                appDirPath = Path.Combine(Program.LocalRoot, "App", "v" + Program.AppVersion);
                Program.WriteIfChanged(Path.Combine(appDirPath, "index.html"), Program.ReadResource("app/index.html"));
                Program.Log("app ready: " + appDirPath);
            }
            catch (Exception ex)
            {
                Program.Log("EXCEPTION(prepare): " + ex);
                MessageBox.Show(this, "启动失败：" + ex.Message, Program.WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
                return;
            }
            await StartWebViewAsync(false);
        }

        private async System.Threading.Tasks.Task StartWebViewAsync(bool safeMode)
        {
            try
            {
                if (safeMode) await System.Threading.Tasks.Task.Delay(500);

                string debugPort = Environment.GetEnvironmentVariable("TUBI_DEBUG_PORT");
                string extra = "";
                if (!string.IsNullOrEmpty(debugPort)) extra = "--remote-debugging-port=" + debugPort;
                bool forceSafe = Environment.GetEnvironmentVariable("TUBI_NO_SANDBOX") == "1";
                if (safeMode || forceSafe)
                {
                    extra = string.IsNullOrEmpty(extra) ? "--no-sandbox" : (extra + " --no-sandbox");
                }

                CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(
                    string.IsNullOrEmpty(extra) ? null : extra, null, null, false, null);
                string udf = Path.Combine(Program.LocalRoot, "WebView2");
                Program.Log("creating env, safeMode=" + safeMode + ", args=" + (options.AdditionalBrowserArguments ?? "(none)"));
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, udf, options);
                Program.Log("env created; ensuring core");
                await web.EnsureCoreWebView2Async(env);
                Program.Log("core ready");

                CoreWebView2 core = web.CoreWebView2;
                core.ProcessFailed += OnProcessFailed;
                CoreWebView2Settings st = core.Settings;
                st.AreDefaultContextMenusEnabled = false;
                st.AreDevToolsEnabled = !string.IsNullOrEmpty(debugPort);
                st.IsStatusBarEnabled = false;
                st.IsZoomControlEnabled = false;
                st.AreBrowserAcceleratorKeysEnabled = false;
                st.IsPasswordAutosaveEnabled = false;
                st.IsGeneralAutofillEnabled = false;

                core.ContainsFullScreenElementChanged += OnFullScreenChanged;
                core.NewWindowRequested += OnNewWindowRequested;
                core.NavigationStarting += delegate { pageReady = false; };
                core.NavigationCompleted += OnNavigationCompleted;
                core.WebMessageReceived += OnWebMessageReceived;

                core.SetVirtualHostNameToFolderMapping("tubi.app", appDirPath, CoreWebView2HostResourceAccessKind.Allow);
                core.Navigate("https://tubi.app/index.html");
                Program.Log("navigate called");
            }
            catch (WebView2RuntimeNotFoundException ex)
            {
                Program.Log("runtime not found: " + ex);
                MessageBox.Show(this,
                    "这台电脑缺少 Microsoft Edge WebView2 运行库，图比需要它才能显示界面。\r\n\r\nWindows 11 一般已自带；如果缺失，请先安装 Microsoft Edge 后再打开图比。",
                    Program.WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Close();
            }
            catch (Exception ex)
            {
                Program.Log("EXCEPTION: " + ex);
                if (!safeMode && !fellBackToSafeMode)
                {
                    fellBackToSafeMode = true;
                    RestartWebViewInSafeMode();
                    return;
                }
                MessageBox.Show(this, "启动失败：" + ex.Message, Program.WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        }

        private void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            Program.Log("ProcessFailed: " + e.ProcessFailedKind + " / " + e.Reason);
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited && !navigatedOk && !fellBackToSafeMode)
            {
                fellBackToSafeMode = true;
                Program.Log("browser exited before first paint, retrying with --no-sandbox");
                try { BeginInvoke(new Action(RestartWebViewInSafeMode)); } catch { }
            }
        }

        // 某些受限环境（如嵌套沙箱、远程/虚拟桌面策略）下 Chromium 沙箱会启动失败，此时自动用 --no-sandbox 重试一次
        private void RestartWebViewInSafeMode()
        {
            try
            {
                if (web.CoreWebView2 != null)
                {
                    try { web.CoreWebView2.ProcessFailed -= OnProcessFailed; } catch { }
                    try { web.CoreWebView2.NavigationCompleted -= OnNavigationCompleted; } catch { }
                    try { web.CoreWebView2.NewWindowRequested -= OnNewWindowRequested; } catch { }
                    try { web.CoreWebView2.ContainsFullScreenElementChanged -= OnFullScreenChanged; } catch { }
                    try { web.CoreWebView2.WebMessageReceived -= OnWebMessageReceived; } catch { }
                }
            }
            catch { }
            try { Controls.Remove(web); web.Dispose(); } catch { }
            web = new WebView2();
            web.Dock = DockStyle.None;
            web.DefaultBackgroundColor = Color.FromArgb(11, 13, 18);
            web.AllowExternalDrop = true;
            Controls.Add(web);
            if (captionBar != null) captionBar.BringToFront();
            LayoutContent();
            splash.Visible = true;
            splash.BringToFront();
            navigatedOk = false;
            var ignored = StartWebViewAsync(true);
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            Program.Log("navigation completed: success=" + e.IsSuccess + " status=" + e.WebErrorStatus);
            if (e.IsSuccess) navigatedOk = true;
            if (!e.IsSuccess)
            {
                if (splash.Visible)
                {
                    splash.Visible = false;
                    MessageBox.Show(this, "界面加载失败（" + e.WebErrorStatus + "），请重新打开图比再试。",
                        Program.WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }
            if (splash.Visible) splash.Visible = false;
            try { web.Focus(); } catch { }
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
        }

        private void OnFullScreenChanged(object sender, object e)
        {
            try
            {
                if (web.CoreWebView2 == null) return;
                bool on = web.CoreWebView2.ContainsFullScreenElement;
                if (on == isFullScreen) return;
                isFullScreen = on;
                if (on)
                {
                    savedBorder = FormBorderStyle;
                    savedState = WindowState;
                    savedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                    FormBorderStyle = FormBorderStyle.None;
                    WindowState = FormWindowState.Normal;
                    Bounds = Screen.FromControl(this).Bounds;
                    LayoutContent();
                }
                else
                {
                    FormBorderStyle = savedBorder;
                    WindowState = FormWindowState.Normal;
                    Bounds = savedBounds;
                    if (savedState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
                    LayoutContent();
                }
            }
            catch { }
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string msg = null;
            try { msg = e.TryGetWebMessageAsString(); } catch { return; }
            if (string.IsNullOrEmpty(msg)) return;

            if (msg.StartsWith("files:", StringComparison.Ordinal))
            {
                // 页面把用户选择/拖入的 File 对象发来，这里解析出真实本地路径回传给页面
                string fid = msg.Substring(6);
                StringBuilder arr = new StringBuilder();
                arr.Append('[');
                try
                {
                    if (e.AdditionalObjects != null)
                    {
                        int count = e.AdditionalObjects.Count;
                        for (int i = 0; i < count; i++)
                        {
                            object o = e.AdditionalObjects[i];
                            CoreWebView2File f = o as CoreWebView2File;
                            string fp = (f != null && f.Path != null) ? f.Path : "";
                            if (i > 0) arr.Append(',');
                            arr.Append(JsonString(fp));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Program.Log("files resolve EX: " + ex.Message);
                }
                arr.Append(']');
                Program.Log("files: " + arr.ToString());
                PostToPage("files-resolved:" + fid + ":" + arr.ToString());
            }
            else if (msg.StartsWith("reveal:", StringComparison.Ordinal))
            {
                RevealInExplorer(msg.Substring(7));
            }
            else if (msg.StartsWith("paste:", StringComparison.Ordinal))
            {
                HandlePasteRead(msg.Substring(6));
            }
            else if (msg == "theme:light")
            {
                ApplyTitleBarTheme(false);
            }
            else if (msg == "theme:dark")
            {
                ApplyTitleBarTheme(true);
            }
            else if (msg == "win:min")
            {
                try { WindowState = FormWindowState.Minimized; }
                catch { }
            }
            else if (msg == "ready")
            {
                pageReady = true;
                FlushPendingOpen();
            }
            else if (msg.StartsWith("dirlist:", StringComparison.Ordinal))
            {
                HandleDirList(msg.Substring(8));
            }
            else if (msg.StartsWith("readimg:", StringComparison.Ordinal))
            {
                HandleReadImage(msg.Substring(8));
            }
            else if (msg.StartsWith("readthumb:", StringComparison.Ordinal))
            {
                HandleReadThumb(msg.Substring(10));
            }
            else if (msg.StartsWith("titleinfo:", StringComparison.Ordinal))
            {
                SetWindowTitleExtra(msg.Substring(10));
            }
            else if (msg.StartsWith("openurl:", StringComparison.Ordinal))
            {
                HandleOpenUrl(msg.Substring(8));
            }
            else if (msg == "assoc:enable")
            {
                Assoc.Enable(Program.CurrentExePath());
            }
            else if (msg == "assoc:disable")
            {
                Assoc.Disable();
            }
            else if (msg == "assoc:query")
            {
                Thread tq = new Thread(delegate() { PostToPage("assoc-status:" + Assoc.QueryStatusJson()); });
                tq.IsBackground = true;
                tq.Start();
            }
            else if (msg.StartsWith("assoc:setdefault:", StringComparison.Ordinal))
            {
                string payload = msg.Substring("assoc:setdefault:".Length);
                Thread ts = new Thread(delegate() { PostToPage("assoc-setresult:" + Assoc.SetDefaultJson(payload)); });
                ts.IsBackground = true;
                ts.Start();
            }
            else if (msg.StartsWith("update:install:", StringComparison.Ordinal))
            {
                HandleUpdateInstall(msg.Substring(15));
            }
        }

        private static bool SplitIdRest(string payload, out string id, out string rest)
        {
            id = ""; rest = "";
            if (string.IsNullOrEmpty(payload)) return false;
            int sep = payload.IndexOf(':');
            if (sep <= 0) return false;
            id = payload.Substring(0, sep);
            rest = payload.Substring(sep + 1);
            return true;
        }

        private static int NaturalCompare(string a, string b)
        {
            if (a == null) a = "";
            if (b == null) b = "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                char ca = a[i], cb = b[j];
                bool da = ca >= '0' && ca <= '9';
                bool db = cb >= '0' && cb <= '9';
                if (da && db)
                {
                    int si = i, sj = j;
                    while (i < a.Length && a[i] >= '0' && a[i] <= '9') i++;
                    while (j < b.Length && b[j] >= '0' && b[j] <= '9') j++;
                    string na = a.Substring(si, i - si).TrimStart('0');
                    string nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length - nb.Length;
                    int c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                    int lc = (i - si) - (j - sj);
                    if (lc != 0) return lc;
                    continue;
                }
                int ci = char.ToUpperInvariant(ca).CompareTo(char.ToUpperInvariant(cb));
                if (ci != 0) return ci;
                i++; j++;
            }
            return (a.Length - i) - (b.Length - j);
        }

        private void HandleDirList(string payload)
        {
            string id, dir;
            if (!SplitIdRest(payload, out id, out dir)) return;
            Thread td = new Thread(delegate() { DoDirList(id, dir); });
            td.IsBackground = true;
            td.Start();
        }

        private void DoDirList(string id, string dir)
        {
            string json;
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    json = "{\"ok\":false,\"error\":" + JsonString("文件夹不存在") + "}";
                }
                else
                {
                    List<string> files = new List<string>();
                    string[] all = Directory.GetFiles(dir);
                    for (int i = 0; i < all.Length; i++)
                    {
                        string fp = all[i];
                        string ext = "";
                        try { ext = Path.GetExtension(fp).ToLowerInvariant(); } catch { ext = ""; }
                        if (Program.IsImageExt(ext)) files.Add(fp);
                    }
                    files.Sort(delegate(string x, string y)
                    {
                        int c = NaturalCompare(Path.GetFileName(x), Path.GetFileName(y));
                        if (c != 0) return c;
                        return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
                    });
                    StringBuilder sb = new StringBuilder();
                    sb.Append("{\"ok\":true,\"dir\":").Append(JsonString(dir)).Append(",\"files\":[");
                    for (int i = 0; i < files.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(JsonString(files[i]));
                    }
                    sb.Append("]}");
                    json = sb.ToString();
                }
            }
            catch (Exception ex)
            {
                json = "{\"ok\":false,\"error\":" + JsonString(ex.Message) + "}";
            }
            PostToPage("dirlist-res:" + id + ":" + json);
        }

        private void HandleReadImage(string payload)
        {
            string id, path;
            if (!SplitIdRest(payload, out id, out path)) return;
            Thread ti = new Thread(delegate() { DoReadImage(id, path); });
            ti.IsBackground = true;
            ti.Start();
        }

        // 宿主后台直接解码并缩小为最多 200px 的小缩略图，避免把几 MB 的原图分块 base64 传给页面
        private static readonly Semaphore ThumbGate = new Semaphore(6, 6);

        private void SetWindowTitleExtra(string extra)
        {
            try
            {
                string clean = (extra ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                if (clean.Length > 220) clean = clean.Substring(0, 220);
                string target = clean.Length > 0 ? Program.WindowTitle + " - " + clean : Program.WindowTitle;
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        try
                        {
                            if (IsDisposed) return;
                            Text = target;
                            if (captionBar != null) { captionBar.Title = target; captionBar.Invalidate(); }
                        }
                        catch { }
                    });
                }
                else
                {
                    Text = target;
                    if (captionBar != null) { captionBar.Title = target; captionBar.Invalidate(); }
                }
            }
            catch { }
        }

        private void HandleReadThumb(string payload)
        {
            string id, path;
            if (!SplitIdRest(payload, out id, out path)) return;
            Thread tt = new Thread(delegate()
            {
                ThumbGate.WaitOne();
                try { DoReadThumb(id, path); }
                finally { ThumbGate.Release(); }
            });
            tt.IsBackground = true;
            tt.Start();
        }

        private void DoReadThumb(string id, string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new Exception("文件不存在");
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (!Program.IsImageExt(ext)) throw new Exception("不是支持的图片格式");
                FileInfo fi = new FileInfo(path);
                if (fi.Length > 80L * 1024 * 1024) throw new Exception("图片超过 80MB");

                byte[] outBytes;
                int outW = 0, outH = 0;
                bool usePng;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (Image full = Image.FromStream(fs, false, false))
                {
                    if (full.Width <= 0 || full.Height <= 0) throw new Exception("图片尺寸无效");
                    double scale = Math.Min(200.0 / full.Width, 200.0 / full.Height);
                    if (scale > 1.0) scale = 1.0;
                    int w = Math.Max(1, (int)Math.Round(full.Width * scale));
                    int h = Math.Max(1, (int)Math.Round(full.Height * scale));
                    outW = w; outH = h;
                    usePng = ext == ".png" || ext == ".gif" || ext == ".ico" || Image.IsAlphaPixelFormat(full.PixelFormat);
                    using (Bitmap bmp = new Bitmap(w, h, usePng ? System.Drawing.Imaging.PixelFormat.Format32bppArgb : System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.Transparent);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(full, new Rectangle(0, 0, w, h), 0, 0, full.Width, full.Height, GraphicsUnit.Pixel);
                        }
                        using (MemoryStream ms = new MemoryStream())
                        {
                            if (usePng)
                            {
                                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                            }
                            else
                            {
                                ImageCodecInfo jpgEnc = null;
                                ImageCodecInfo[] encs = ImageCodecInfo.GetImageEncoders();
                                for (int i = 0; i < encs.Length; i++)
                                {
                                    if (encs[i].MimeType == "image/jpeg") { jpgEnc = encs[i]; break; }
                                }
                                using (EncoderParameters ep = new EncoderParameters(1))
                                {
                                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                                    if (jpgEnc != null) bmp.Save(ms, jpgEnc, ep);
                                    else bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                                }
                            }
                            outBytes = ms.ToArray();
                        }
                    }
                }
                string b64 = Convert.ToBase64String(outBytes);
                string mime = usePng ? "image/png" : "image/jpeg";
                string json = "{\"ok\":true,\"w\":" + outW + ",\"h\":" + outH + ",\"thumb\":\"data:" + mime + ";base64," + b64 + "\"}";
                PostToPage("thumb-res:" + id + ":" + json);
            }
            catch (Exception ex)
            {
                string json = "{\"ok\":false,\"error\":" + JsonString(ex.Message) + "}";
                PostToPage("thumb-res:" + id + ":" + json);
            }
        }

        private void DoReadImage(string id, string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new Exception("文件不存在");
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (!Program.IsImageExt(ext)) throw new Exception("不是支持的图片格式");
                FileInfo fi = new FileInfo(path);
                if (fi.Length > 80L * 1024 * 1024) throw new Exception("图片超过 80MB");
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0) throw new Exception("文件为空");
                string b64 = Convert.ToBase64String(bytes);
                string meta = "{\"ok\":true,\"name\":" + JsonString(fi.Name) + ",\"path\":" + JsonString(fi.FullName)
                    + ",\"mime\":" + JsonString(MimeFromExt(ext)) + ",\"len\":" + bytes.Length + "}";
                PostToPage("readimg-meta:" + id + ":" + meta);
                const int CHUNK = 120000;
                for (int off = 0; off < b64.Length; off += CHUNK)
                {
                    int len = Math.Min(CHUNK, b64.Length - off);
                    PostToPage("readimg-chunk:" + id + ":" + b64.Substring(off, len));
                }
                PostToPage("readimg-end:" + id);
            }
            catch (Exception ex)
            {
                string meta = "{\"ok\":false,\"error\":" + JsonString(ex.Message) + "}";
                PostToPage("readimg-meta:" + id + ":" + meta);
            }
        }

        private void HandleOpenUrl(string url)
        {
            try
            {
                url = (url ?? "").Trim();
                const string msDef = "ms-settings:defaultapps";
                bool msOk = url.StartsWith(msDef, StringComparison.OrdinalIgnoreCase)
                    && (url.Length == msDef.Length || url[msDef.Length] == '?');
                bool ok = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || msOk;
                if (!ok) return;
                if (Environment.GetEnvironmentVariable("TUBI_OPENURL_LOG_ONLY") == "1")
                {
                    Program.Log("openurl (log only): " + url);
                    return;
                }
                Process.Start(url);
            }
            catch (Exception ex)
            {
                Program.Log("openurl EX: " + ex.Message);
            }
        }

        private void PostUpdateProgress(int pct)
        {
            PostToPage("update-progress:" + pct);
        }

        private void PostUpdateStatus(bool ok, string msg, bool test)
        {
            string json = "{\"ok\":" + (ok ? "true" : "false") + ",\"test\":" + (test ? "true" : "false") + ",\"msg\":" + JsonString(msg) + "}";
            PostToPage("update-status:" + json);
        }

        private static string ExtractJsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return "";
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            string raw = m.Groups[1].Value;
            raw = raw.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\/", "/");
            return raw;
        }

        private static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private void HandleUpdateInstall(string json)
        {
            string url = ExtractJsonString(json, "url");
            string ver = ExtractJsonString(json, "version");
            string sha = ExtractJsonString(json, "sha256");
            if (string.IsNullOrEmpty(url))
            {
                PostUpdateStatus(false, "更新地址无效", false);
                return;
            }
            Thread t = new Thread(delegate() { DoUpdateInstall(url, ver, sha); });
            t.IsBackground = true;
            t.Start();
        }

        private void DownloadUpdateFile(string url, string dest)
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Tubi/" + Program.AppVersion;
            req.AllowAutoRedirect = true;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 30000;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream rs = resp.GetResponseStream())
            using (FileStream fs = new FileStream(dest, FileMode.Create, FileAccess.Write))
            {
                long total = resp.ContentLength;
                byte[] buf = new byte[81920];
                int n; long got = 0; int lastPct = -1;
                while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, n);
                    got += n;
                    if (total > 0)
                    {
                        int pct = (int)(got * 90 / total);
                        if (pct != lastPct) { lastPct = pct; PostUpdateProgress(pct); }
                    }
                }
            }
        }

        private void DoUpdateInstall(string url, string ver, string expectedSha)
        {
            try
            {
                string testSource = Environment.GetEnvironmentVariable("TUBI_UPDATE_TEST_SOURCE");
                bool testMode = !string.IsNullOrEmpty(testSource);
                string dir = Path.Combine(Program.LocalRoot, "updates");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string verSafe = Regex.Replace(string.IsNullOrEmpty(ver) ? "new" : ver, "[^0-9A-Za-z._-]", "");
                string newFile = Path.Combine(dir, "Tubi-v" + verSafe + ".exe");
                if (File.Exists(newFile)) { try { File.Delete(newFile); } catch { } }
                string curExe = Program.CurrentExePath();
                string testTarget = Environment.GetEnvironmentVariable("TUBI_UPDATE_TEST_TARGET");
                string target = testMode ? (string.IsNullOrEmpty(testTarget) ? Path.Combine(dir, "target.exe") : testTarget) : curExe;
                if (string.IsNullOrEmpty(target)) throw new Exception("无法定位当前程序路径");

                if (testMode)
                {
                    PostUpdateProgress(15);
                    File.Copy(testSource, newFile, true);
                    PostUpdateProgress(60);
                }
                else
                {
                    PostUpdateProgress(1);
                    try { DownloadUpdateFile(url, newFile); }
                    catch (WebException wex)
                    {
                        throw new Exception("下载失败：" + wex.Message);
                    }
                }

                FileInfo fi = new FileInfo(newFile);
                if (!fi.Exists || fi.Length < 200 * 1024) throw new Exception("下载的文件不完整");
                byte[] head = new byte[2];
                using (FileStream fs = File.OpenRead(newFile))
                {
                    if (fs.Read(head, 0, 2) != 2) throw new Exception("更新文件读取失败");
                }
                if (head[0] != (byte)'M' || head[1] != (byte)'Z') throw new Exception("下载的文件不是有效的程序文件");
                PostUpdateProgress(85);
                if (!string.IsNullOrEmpty(expectedSha))
                {
                    string actual = Sha256File(newFile);
                    if (!actual.Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("文件校验失败（SHA256 不一致）");
                }

                if (testMode)
                {
                    if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(newFile), StringComparison.OrdinalIgnoreCase))
                        File.Copy(newFile, target, true);
                    PostUpdateProgress(100);
                    PostUpdateStatus(true, "更新流程验证成功（测试模式）：已下载、校验并写入目标", true);
                    Program.Log("update test ok: " + target);
                    return;
                }

                // 替换当前 exe：运行中的 exe 允许改名，改名后把新文件写到原路径
                string oldFile = target + ".old";
                try
                {
                    if (File.Exists(oldFile)) File.Delete(oldFile);
                    File.Move(target, oldFile);
                    try { File.Copy(newFile, target, true); }
                    catch
                    {
                        try { File.Move(oldFile, target); } catch { }
                        throw;
                    }
                    try { File.Delete(newFile); } catch { }
                }
                catch (Exception ex)
                {
                    Program.Log("update replace failed: " + ex);
                    PostUpdateStatus(false, "无法写入程序所在目录：" + ex.Message, false);
                    return;
                }
                PostUpdateProgress(100);
                PostUpdateStatus(true, "更新完成，正在重启…", false);
                Thread.Sleep(400);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        Program.RestartPath = target;
                        Close();
                    }));
                }
                catch { }
            }
            catch (Exception ex)
            {
                Program.Log("update failed: " + ex);
                PostUpdateStatus(false, ex.Message, false);
            }
        }

        private class PasteItem
        {
            public string Name;
            public string Path;
            public string Mime;
            public string Data;
        }

        private static bool IsImageExt(string ext)
        {
            switch (ext)
            {
                case ".png":
                case ".jpg":
                case ".jpeg":
                case ".webp":
                case ".gif":
                case ".bmp":
                case ".avif":
                case ".svg":
                case ".ico":
                    return true;
            }
            return false;
        }

        private static string MimeFromExt(string ext)
        {
            if (ext == ".jpg" || ext == ".jpeg") return "image/jpeg";
            if (ext == ".webp") return "image/webp";
            if (ext == ".gif") return "image/gif";
            if (ext == ".bmp") return "image/bmp";
            if (ext == ".avif") return "image/avif";
            if (ext == ".svg") return "image/svg+xml";
            if (ext == ".ico") return "image/x-icon";
            return "image/png";
        }

        private PasteItem ReadImageFileItem(string fullPath, string ext)
        {
            try
            {
                FileInfo fi = new FileInfo(fullPath);
                if (!fi.Exists) return null;
                if (fi.Length > 80L * 1024 * 1024) return null;
                if (fi.Length <= 0) return null;
                byte[] bytes = File.ReadAllBytes(fullPath);
                if (bytes.Length == 0) return null;
                PasteItem it = new PasteItem();
                it.Name = System.IO.Path.GetFileName(fullPath);
                it.Path = fi.FullName;
                it.Mime = MimeFromExt(ext);
                it.Data = Convert.ToBase64String(bytes);
                return it;
            }
            catch (Exception ex)
            {
                Program.Log("paste file read EX: " + ex.Message);
                return null;
            }
        }

        // 页面点击「粘贴」时由宿主直接读取系统剪贴板：
        // 1) 资源管理器里复制的图片文件（保留真实路径） 2) 截图 / 复制的位图 3) 复制的图片文件路径文本
        // 读取结果按 paste-meta / paste-chunk / paste-end 分块回传，避免单条消息过大
        private void HandlePasteRead(string id)
        {
            List<PasteItem> items = new List<PasteItem>();
            string reason = "empty";
            for (int attempt = 0; attempt < 4; attempt++)
            {
                items.Clear();
                reason = "empty";
                try
                {
                    if (Clipboard.ContainsFileDropList())
                    {
                        System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
                        if (files != null)
                        {
                            for (int i = 0; i < files.Count && items.Count < 4; i++)
                            {
                                string fp = files[i];
                                if (string.IsNullOrEmpty(fp)) continue;
                                string ext = "";
                                try { ext = System.IO.Path.GetExtension(fp).ToLowerInvariant(); } catch { ext = ""; }
                                if (!IsImageExt(ext)) continue;
                                try
                                {
                                    FileInfo fi = new FileInfo(fp);
                                    if (fi.Exists && fi.Length > 80L * 1024 * 1024) { reason = "too-large"; continue; }
                                    PasteItem it = ReadImageFileItem(fp, ext);
                                    if (it != null) items.Add(it);
                                }
                                catch (Exception ex) { Program.Log("paste file EX: " + ex.Message); }
                            }
                        }
                    }

                    if (items.Count == 0 && Clipboard.ContainsImage())
                    {
                        using (Image img = Clipboard.GetImage())
                        {
                            if (img != null)
                            {
                                using (MemoryStream ms = new MemoryStream())
                                {
                                    img.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                                    byte[] bytes = ms.ToArray();
                                    if (bytes.Length > 80 * 1024 * 1024) reason = "too-large";
                                    else if (bytes.Length > 0)
                                    {
                                        PasteItem it = new PasteItem();
                                        it.Name = "剪贴板图片.png";
                                        it.Path = "";
                                        it.Mime = "image/png";
                                        it.Data = Convert.ToBase64String(bytes);
                                        items.Add(it);
                                    }
                                }
                            }
                        }
                    }

                    if (items.Count == 0 && Clipboard.ContainsText())
                    {
                        string txt = "";
                        try { txt = Clipboard.GetText(); } catch { txt = ""; }
                        if (!string.IsNullOrEmpty(txt))
                        {
                            txt = txt.Trim().Trim('"');
                            if (txt.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                            {
                                try { txt = new Uri(txt).LocalPath; } catch { }
                            }
                            string ext = "";
                            try { ext = System.IO.Path.GetExtension(txt).ToLowerInvariant(); } catch { ext = ""; }
                            if (IsImageExt(ext) && File.Exists(txt))
                            {
                                try
                                {
                                    FileInfo fi = new FileInfo(txt);
                                    if (fi.Length > 80L * 1024 * 1024) reason = "too-large";
                                    else
                                    {
                                        PasteItem it = ReadImageFileItem(txt, ext);
                                        if (it != null) items.Add(it);
                                    }
                                }
                                catch (Exception ex) { Program.Log("paste text file EX: " + ex.Message); }
                            }
                        }
                    }
                    break;
                }
                catch (System.Runtime.InteropServices.ExternalException ex)
                {
                    reason = "error";
                    Program.Log("paste clipboard busy (" + attempt + "): " + ex.Message);
                    if (items.Count > 0) break;
                    Thread.Sleep(45);
                }
                catch (Exception ex)
                {
                    reason = "error";
                    Program.Log("paste EX: " + ex);
                    break;
                }
            }

            StringBuilder meta = new StringBuilder();
            meta.Append("{\"ok\":").Append(items.Count > 0 ? "true" : "false");
            if (items.Count == 0) meta.Append(",\"reason\":").Append(JsonString(reason));
            meta.Append(",\"items\":[");
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) meta.Append(',');
                PasteItem it = items[i];
                meta.Append("{\"name\":").Append(JsonString(it.Name));
                meta.Append(",\"path\":").Append(JsonString(it.Path));
                meta.Append(",\"mime\":").Append(JsonString(it.Mime));
                meta.Append(",\"len\":").Append(it.Data.Length);
                meta.Append('}');
            }
            meta.Append("]}");
            PostToPage("paste-meta:" + id + ":" + meta.ToString());
            if (items.Count == 0)
            {
                Program.Log("paste: empty (" + reason + ")");
                return;
            }
            const int CHUNK = 120000;
            for (int i = 0; i < items.Count; i++)
            {
                string data = items[i].Data;
                for (int off = 0; off < data.Length; off += CHUNK)
                {
                    int len = Math.Min(CHUNK, data.Length - off);
                    PostToPage("paste-chunk:" + id + ":" + i + ":" + data.Substring(off, len));
                }
            }
            PostToPage("paste-end:" + id);
            Program.Log("paste: " + items.Count + " item(s) -> " + id);
        }

        private static string JsonString(string s)
        {
            if (s == null) s = "";
            StringBuilder sb = new StringBuilder(s.Length + 8);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\b') sb.Append("\\b");
                else if (c == '\f') sb.Append("\\f");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static void RunExplorer(string args)
        {
            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            ProcessStartInfo psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            Process.Start(psi);
        }

        // 在资源管理器中定位原文件；文件被移动/删除时退而打开它原来的所在文件夹
        private void RevealInExplorer(string rawPath)
        {
            string result = "reveal-fail";
            try
            {
                if (!string.IsNullOrEmpty(rawPath))
                {
                    string path = Path.GetFullPath(rawPath.Trim());
                    bool logOnly = Environment.GetEnvironmentVariable("TUBI_REVEAL_LOG_ONLY") == "1";
                    if (File.Exists(path))
                    {
                        if (logOnly) Program.Log("reveal ok (log only): " + path);
                        else
                        {
                            RunExplorer("/select,\"" + path + "\"");
                            Program.Log("reveal ok: " + path);
                        }
                        result = "reveal-ok";
                    }
                    else
                    {
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                        {
                            if (logOnly) Program.Log("reveal moved (log only): " + dir);
                            else
                            {
                                if (dir.Length <= 3) RunExplorer("/root," + dir);
                                else RunExplorer("/select,\"" + dir + "\"");
                                Program.Log("reveal moved: " + path + " -> " + dir);
                            }
                            result = "reveal-moved";
                        }
                        else
                        {
                            Program.Log("reveal missing: " + path);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Program.Log("reveal EX: " + ex.Message);
                result = "reveal-fail";
            }
            PostToPage(result);
        }

        private void PostToPage(string msg)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(PostToPage), msg); } catch { }
                return;
            }
            try
            {
                if (web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsString(msg);
            }
            catch { }
        }

        // ================= 原生标题栏内「皮肤 / 三条杠」随动按钮 =================
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLongPtrNative(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int GetWindowLongNative(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern bool AdjustWindowRectExForDpi(ref RECT lpRect, uint dwStyle, bool bMenu, uint dwExStyle, uint dpi);
        [DllImport("user32.dll")] private static extern bool AdjustWindowRectEx(ref RECT lpRect, uint dwStyle, bool bMenu, uint dwExStyle);

        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const uint WS_MAXIMIZE = 0x01000000u;

        private static uint GetWinLong(IntPtr hwnd, int index)
        {
            try
            {
                if (IntPtr.Size == 8) return (uint)(long)GetWindowLongPtrNative(hwnd, index);
                return (uint)GetWindowLongNative(hwnd, index);
            }
            catch { return 0u; }
        }

        // 按窗口样式（而非当前矩形）取得左/右/下边框厚度，避免与自身的 NCCALCSIZE 改动形成反馈
        private bool GetFrameInsets(ref int left, ref int right, ref int bottom)
        {
            try
            {
                if (!IsHandleCreated) return false;
                uint style = GetWinLong(Handle, GWL_STYLE);
                uint ex = GetWinLong(Handle, GWL_EXSTYLE);
                if (style == 0u) return false;
                RECT r = new RECT();
                r.Left = 0; r.Top = 0; r.Right = 0; r.Bottom = 0;
                bool ok = false;
                try { ok = AdjustWindowRectExForDpi(ref r, style, false, ex, SafeDpi()); } catch { ok = false; }
                if (!ok) { try { ok = AdjustWindowRectEx(ref r, style, false, ex); } catch { ok = false; } }
                if (!ok) return false;
                left = r.Left < 0 ? -r.Left : 0;
                right = r.Right > 0 ? r.Right : 0;
                bottom = r.Bottom > 0 ? r.Bottom : 0;
                return true;
            }
            catch { return false; }
        }

        public bool IsFullScreenNow { get { return isFullScreen; } }

        public bool IsZoomedNow()
        {
            try { return (GetWinLong(Handle, GWL_STYLE) & WS_MAXIMIZE) != 0u; } catch { return false; }
        }

        // 顶部边缘是否可以缩放（非全屏、非最大化）
        public bool CanResizeFromTop()
        {
            try { return !isFullScreen && !IsZoomedNow(); } catch { return false; }
        }

        public void ToggleMaximize()
        {
            try
            {
                WindowState = IsZoomedNow() ? FormWindowState.Normal : FormWindowState.Maximized;
            }
            catch { }
        }

        // 让系统接管这次拖拽：标题栏拖动(HTCAPTION=2) / 顶部缩放(HTTOP=12,HTTOPLEFT=13,HTTOPRIGHT=14)
        // 走系统原生循环，保留 Aero Snap、贴边吸附、从最大化拖出还原等行为
        public void StartSystemDrag(int hitCode)
        {
            try
            {
                ReleaseCapture();
                SendMessage(Handle, 0x00A1 /*WM_NCLBUTTONDOWN*/, new IntPtr(hitCode), IntPtr.Zero);
            }
            catch { }
        }

        private static uint DpiOf(IntPtr hwnd)
        {
            try { uint d = GetDpiForWindow(hwnd); return d > 0 ? d : 96u; }
            catch { return 96u; }
        }

        private static int SysMetricDpi(int idx, uint dpi)
        {
            try { int v = GetSystemMetricsForDpi(idx, dpi); if (v > 0) return v; }
            catch { }
            try { return GetSystemMetrics(idx); } catch { return 0; }
        }

        // ==================== 自绘标题栏（整窗自绘，按钮作为标题栏内的普通按钮） ====================
        // 通过 WM_NCCALCSIZE 将客户区精确设为窗口可见外框（最大化时为显示器工作区），
        // 再在客户区顶部自绘标题栏：背景、标题文字、皮肤、主菜单、最小化、最大化/还原、关闭。
        // 优势：按钮永不超出窗口；底色由本控件直接绘制、与皮肤同步无延迟；拖动无任何取色/跟随开销。

        private uint SafeDpi()
        {
            try { return IsHandleCreated ? DpiOf(Handle) : 96u; } catch { return 96u; }
        }

        private int CaptionHeight
        {
            get
            {
                uint dpi = SafeDpi();
                return Math.Max(24, (int)Math.Round(32 * (dpi / 96.0)));
            }
        }

        private int CaptionButtonWidth
        {
            get
            {
                uint dpi = SafeDpi();
                return Math.Max(32, (int)Math.Round(46 * (dpi / 96.0)));
            }
        }

        private int CaptionGrip
        {
            get
            {
                uint dpi = SafeDpi();
                return Math.Max(4, (int)Math.Round(6 * (dpi / 96.0)));
            }
        }

        private RECT GetVisibleFrameRect(IntPtr hwnd)
        {
            RECT er;
            if (DwmGetWindowAttribute(hwnd, 9, out er, Marshal.SizeOf(typeof(RECT))) == 0 &&
                er.Right > er.Left && er.Bottom > er.Top)
            {
                return er;
            }
            GetWindowRect(hwnd, out er);
            return er;
        }

        private RECT GetMonitorWorkArea(IntPtr hwnd)
        {
            try
            {
                IntPtr hMon = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (GetMonitorInfo(hMon, ref mi)) return mi.rcWork;
            }
            catch { }
            Rectangle wa = Screen.FromHandle(hwnd).WorkingArea;
            RECT r;
            r.Left = wa.Left; r.Top = wa.Top; r.Right = wa.Right; r.Bottom = wa.Bottom;
            return r;
        }

        private void LayoutContent()
        {
            try
            {
                if (captionBar == null || web == null) return;
                int w = ClientSize.Width, h = ClientSize.Height;
                int ch = isFullScreen ? 0 : CaptionHeight;
                captionBar.SetBounds(0, 0, Math.Max(0, w), ch);
                captionBar.Visible = ch > 0;
                web.SetBounds(0, ch, Math.Max(0, w), Math.Max(0, h - ch));
                if (splash != null) splash.SetBounds(0, ch, Math.Max(0, w), Math.Max(0, h - ch));
                // 菜单按钮右缘到窗口右缘 = 最小化 + 最大化 + 关闭 三个按钮宽（CSS px 即 DIP）
                lastMenuCssRight = 3 * 46;
            }
            catch { }
        }

        private void OnCaptionButton(int idx)
        {
            try
            {
                if (idx == 1) PostToPage("hostaction:skin");
                else if (idx == 2) PostToPage("hostmenu:toggle:" + lastMenuCssRight);
                else if (idx == 3) WindowState = FormWindowState.Minimized;
                else if (idx == 4) ToggleMaximize();
                else if (idx == 5) Close();
                if (idx == 1 || idx == 2)
                {
                    BeginInvoke(new Action(delegate
                    {
                        try { if (web != null && !web.IsDisposed) web.Focus(); } catch { }
                    }));
                }
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NCCALCSIZE_PARAMS
        {
            public RECT rgrc0;
            public RECT rgrc1;
            public RECT rgrc2;
            public IntPtr lppos;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x0083: // WM_NCCALCSIZE：把系统标题栏并入客户区，由自绘标题栏接管
                    if (m.WParam == IntPtr.Zero || isFullScreen) { base.WndProc(ref m); return; }
                    try
                    {
                        NCCALCSIZE_PARAMS np = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(NCCALCSIZE_PARAMS));
                        if (IsZoomedNow())
                        {
                            // 最大化：客户区 = 显示器工作区（不压任务栏，也不因系统外扩越界）
                            np.rgrc0 = GetMonitorWorkArea(Handle);
                        }
                        else
                        {
                            // 进入时 rgrc0 是系统提议的窗口矩形；返回 0 时系统直接把它当作客户区矩形。
                            // 因此必须显式算出客户区：顶部（系统标题栏）整体并入，左右/下扣掉边框保留原生缩放区。
                            int bl = 0, br = 0, bb = 0;
                            GetFrameInsets(ref bl, ref br, ref bb);
                            RECT w = np.rgrc0;
                            np.rgrc0.Left = w.Left + bl;
                            np.rgrc0.Top = w.Top;
                            np.rgrc0.Right = w.Right - br;
                            np.rgrc0.Bottom = w.Bottom - bb;
                        }
                        Marshal.StructureToPtr(np, m.LParam, false);
                        m.Result = IntPtr.Zero;
                    }
                    catch { base.WndProc(ref m); }
                    return;

                case 0x0084: // WM_NCHITTEST：只负责窗口自身的顶部边缘缩放；标题栏区域由 TitleBarPanel 自己处理
                    try
                    {
                        if (CanResizeFromTop())
                        {
                            int sx = (short)((int)m.LParam & 0xFFFF);
                            int sy = (short)(((int)m.LParam >> 16) & 0xFFFF);
                            POINT sp = new POINT { X = sx, Y = sy };
                            ScreenToClient(Handle, ref sp);
                            int grip = CaptionGrip;
                            int w = ClientSize.Width;
                            if (sp.Y < grip && sp.X >= -grip && sp.X < w + grip)
                            {
                                if (sp.X < grip) { m.Result = new IntPtr(13); return; }      // HTTOPLEFT
                                if (sp.X >= w - grip) { m.Result = new IntPtr(14); return; } // HTTOPRIGHT
                                m.Result = new IntPtr(12); return;                           // HTTOP
                            }
                        }
                    }
                    catch { }
                    base.WndProc(ref m);
                    return;

                case 0x0005: // WM_SIZE
                    base.WndProc(ref m);
                    try { LayoutContent(); if (captionBar != null) captionBar.Invalidate(); } catch { }
                    return;

                case 0x02E0: // WM_DPICHANGED
                    base.WndProc(ref m);
                    try { LayoutContent(); if (captionBar != null) captionBar.Invalidate(); } catch { }
                    return;

                case 0x0086: // WM_NCACTIVATE
                    base.WndProc(ref m);
                    try { if (captionBar != null) { captionBar.Active = m.WParam != IntPtr.Zero; captionBar.Invalidate(); } } catch { }
                    return;
            }
            base.WndProc(ref m);
        }

        // 标题栏控件：自绘背景、标题文字与 5 个按钮（皮肤 / 主菜单 / 最小化 / 最大化还原 / 关闭）
        private sealed class TitleBarPanel : Panel
        {
            private MainForm ownerForm;
            public bool Dark = true;
            public bool Active = true;
            public string Title = "";
            private int hoverIdx = 0;
            private int downIdx = 0;
            private Font iconFont = null;
            private Font titleFont = null;
            private float curFontPx = 0f;
            private static string resolvedFontName = null;

            public TitleBarPanel(MainForm owner)
            {
                ownerForm = owner;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                SetStyle(ControlStyles.Selectable, false);
                BackColor = Color.FromArgb(32, 31, 37);
            }

            private static string IconFontName()
            {
                if (resolvedFontName != null) return resolvedFontName;
                try
                {
                    using (System.Drawing.Text.InstalledFontCollection ifc = new System.Drawing.Text.InstalledFontCollection())
                    {
                        foreach (FontFamily ff in ifc.Families)
                        {
                            if (string.Equals(ff.Name, "Segoe Fluent Icons", StringComparison.OrdinalIgnoreCase)) { resolvedFontName = ff.Name; return resolvedFontName; }
                        }
                        foreach (FontFamily ff in ifc.Families)
                        {
                            if (string.Equals(ff.Name, "Segoe MDL2 Assets", StringComparison.OrdinalIgnoreCase)) { resolvedFontName = ff.Name; return resolvedFontName; }
                        }
                    }
                }
                catch { }
                resolvedFontName = "Segoe UI Symbol";
                return resolvedFontName;
            }

            private void EnsureFonts()
            {
                uint dpi = ownerForm.IsHandleCreated ? DpiOf(ownerForm.Handle) : 96u;
                float px = 11f * (dpi / 96f);
                if (iconFont == null || Math.Abs(curFontPx - px) > 0.5f)
                {
                    if (iconFont != null) { try { iconFont.Dispose(); } catch { } iconFont = null; }
                    try { iconFont = new Font(IconFontName(), px, FontStyle.Regular, GraphicsUnit.Pixel); curFontPx = px; } catch { }
                }
                if (titleFont == null)
                {
                    try { titleFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point); } catch { }
                }
            }

            // 索引：1=皮肤 2=主菜单 3=最小化 4=最大化/还原 5=关闭（从右往左依次为 5,4,3,2,1）
            private Rectangle ButtonRect(int idx)
            {
                int bw = ownerForm.CaptionButtonWidth;
                int fromRight = 6 - idx; // close=1, max=2, min=3, menu=4, skin=5
                return new Rectangle(Width - fromRight * bw, 0, bw, Height);
            }

            public int HitTestIndex(int x, int y)
            {
                if (y < 0 || y >= Height || Height <= 0) return 0;
                for (int i = 1; i <= 5; i++)
                {
                    if (ButtonRect(i).Contains(x, y)) return i;
                }
                return 0;
            }

            public void SetHover(int idx)
            {
                if (hoverIdx == idx) return;
                hoverIdx = idx;
                Invalidate();
            }

            private static Color Blend(Color a, Color b, double t)
            {
                return Color.FromArgb(
                    (int)Math.Round(a.R + (b.R - a.R) * t),
                    (int)Math.Round(a.G + (b.G - a.G) * t),
                    (int)Math.Round(a.B + (b.B - a.B) * t));
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                SetHover(HitTestIndex(e.X, e.Y));
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                hoverIdx = 0;
                downIdx = 0;
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                int idx = HitTestIndex(e.X, e.Y);
                if (idx != 0)
                {
                    downIdx = idx;
                    Capture = true;
                    Invalidate();
                    return;
                }
                if (e.Clicks >= 2)
                {
                    ownerForm.ToggleMaximize();
                    return;
                }
                // 标题栏空白：交给系统原生拖动（保留 Aero Snap / 贴边 / 拖出还原）
                ownerForm.StartSystemDrag(2);
            }

            // 顶部边缘缩放：命中测试返回 HTTOP/HTTOPLEFT/HTTOPRIGHT，并把按下转发给窗口
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0084 /*WM_NCHITTEST*/)
                {
                    try
                    {
                        if (ownerForm.CanResizeFromTop())
                        {
                            int sx = (short)((int)m.LParam & 0xFFFF);
                            int sy = (short)(((int)m.LParam >> 16) & 0xFFFF);
                            POINT sp = new POINT { X = sx, Y = sy };
                            ScreenToClient(Handle, ref sp);
                            int grip = ownerForm.CaptionGrip;
                            if (sp.Y < grip)
                            {
                                if (sp.X < grip) { m.Result = new IntPtr(13); return; }
                                if (sp.X >= Width - grip) { m.Result = new IntPtr(14); return; }
                                m.Result = new IntPtr(12); return;
                            }
                        }
                    }
                    catch { }
                }
                else if (m.Msg == 0x00A1 /*WM_NCLBUTTONDOWN*/)
                {
                    int ht = (int)m.WParam;
                    if (ht == 12 || ht == 13 || ht == 14)
                    {
                        try { ownerForm.StartSystemDrag(ht); } catch { }
                        return;
                    }
                }
                base.WndProc(ref m);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button == MouseButtons.Left)
                {
                    int up = HitTestIndex(e.X, e.Y);
                    int down = downIdx;
                    downIdx = 0;
                    Capture = false;
                    Invalidate();
                    if (down != 0 && down == up) ownerForm.OnCaptionButton(down);
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                Color bg = Dark ? Color.FromArgb(32, 31, 37) : Color.FromArgb(243, 244, 247);
                g.Clear(bg);
                BackColor = bg;
                EnsureFonts();
                Color fg = !Active ? Color.FromArgb(150, 150, 150) : (Dark ? Color.FromArgb(242, 242, 242) : Color.FromArgb(24, 24, 24));

                // 左侧：先画应用小图标，再画标题文字（遇到按钮区自动省略）
                int bw = ownerForm.CaptionButtonWidth;
                uint dpi = DpiOf(ownerForm.Handle);
                int pad = Math.Max(6, (int)Math.Round(12 * (dpi / 96.0)));
                int iconSize = Math.Max(14, (int)Math.Round(16 * (dpi / 96.0)));
                int iconGap = Math.Max(4, (int)Math.Round(8 * (dpi / 96.0)));
                int textLeft = pad;
                try
                {
                    Icon ic = ownerForm.Icon;
                    if (ic != null && Height > iconSize + 2)
                    {
                        g.DrawIcon(ic, new Rectangle(pad, (Height - iconSize) / 2, iconSize, iconSize));
                        textLeft = pad + iconSize + iconGap;
                    }
                }
                catch { }
                int textRight = Width - 5 * bw - pad;
                if (titleFont != null && textRight > textLeft + 20)
                {
                    TextRenderer.DrawText(g, Title ?? "", titleFont,
                        new Rectangle(textLeft, 0, textRight - textLeft, Height), fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                }

                // 5 个按钮
                System.Drawing.Text.TextRenderingHint oldHint = g.TextRenderingHint;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    sf.FormatFlags |= StringFormatFlags.NoWrap;
                    for (int i = 1; i <= 5; i++)
                    {
                        Rectangle rr = ButtonRect(i);
                        bool hov = hoverIdx == i;
                        bool down = downIdx == i;
                        Color iconColor = fg;
                        if (i == 5 && (hov || down))
                        {
                            using (Brush rb = new SolidBrush(down ? Color.FromArgb(179, 37, 27) : Color.FromArgb(196, 43, 28))) g.FillRectangle(rb, rr);
                            iconColor = Color.White;
                        }
                        else if (hov || down)
                        {
                            double alpha = down ? (Dark ? 0.05 : 0.04) : (Dark ? 0.09 : 0.06);
                            using (Brush hb = new SolidBrush(Blend(bg, Dark ? Color.White : Color.Black, alpha))) g.FillRectangle(hb, rr);
                        }
                        string glyph;
                        if (i == 1) glyph = Dark ? "\uE708" : "\uE706";
                        else if (i == 2) glyph = "\uE700";
                        else if (i == 3) glyph = "\uE921";
                        else if (i == 4) glyph = ownerForm.WindowState == FormWindowState.Maximized ? "\uE923" : "\uE922";
                        else glyph = "\uE8BB";
                        if (iconFont != null)
                        {
                            using (Brush fb = new SolidBrush(iconColor))
                            {
                                g.DrawString(glyph, iconFont, fb, new RectangleF(rr.X, rr.Y, rr.Width, rr.Height + 1), sf);
                            }
                        }
                    }
                }
                g.TextRenderingHint = oldHint;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    if (iconFont != null) { try { iconFont.Dispose(); } catch { } iconFont = null; }
                    if (titleFont != null) { try { titleFont.Dispose(); } catch { } titleFont = null; }
                }
                base.Dispose(disposing);
            }
        }
    }

    // 当前用户下的图片文件关联：写入 HKCU\Software\Classes（ProgID / Applications / OpenWithProgids / Capabilities）
    // 不修改系统默认打开方式（Windows 10/11 的 UserChoice 受保护，需要用户在系统设置里确认）
    internal static class Assoc
    {
        private static readonly string[] Exts = new string[] { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".avif", ".svg", ".ico" };

        // ================= 设为默认（A：写 UserChoice + Hash 并校验；B：页面回退打开系统设置页） =================

        private const string Experience = "user choice set via windows user experience {d18b6dd5-6124-4341-9318-804003bafa0b}";

        [DllImport("advapi32.dll", EntryPoint = "RegQueryInfoKey", CallingConvention = CallingConvention.Winapi, SetLastError = true)]
        private static extern int RegQueryInfoKey(
            IntPtr hKey, IntPtr lpClass, IntPtr lpcbClass, IntPtr lpReserved,
            IntPtr lpcSubKeys, IntPtr lpcbMaxSubKeyLen, IntPtr lpcbMaxClassLen,
            IntPtr lpcValues, IntPtr lpcbMaxValueNameLen, IntPtr lpcbMaxValueLen,
            IntPtr lpcbSecurityDescriptor, out long lpftLastWriteTime);

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern uint AssocQueryString(uint flags, uint str, string pszAssoc, string pszExtra, StringBuilder pszOut, ref uint pcchOut);

        private static bool IsTestMode
        {
            get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TUBI_ASSOC_TEST_ROOT")); }
        }

        private static string FileExtsRoot
        {
            get
            {
                string t = Environment.GetEnvironmentVariable("TUBI_ASSOC_TEST_ROOT");
                if (!string.IsNullOrEmpty(t)) return t.Trim('\\') + "\\FileExts";
                return "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\FileExts";
            }
        }

        public static string[] ParseTargetExts(string json)
        {
            List<string> list = new List<string>();
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    Match m = Regex.Match(json, "\"exts\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline);
                    if (m.Success)
                    {
                        MatchCollection mm = Regex.Matches(m.Groups[1].Value, "\"(\\.[^\"]+)\"");
                        foreach (Match x in mm)
                        {
                            string ext = x.Groups[1].Value.ToLowerInvariant();
                            for (int i = 0; i < Exts.Length; i++)
                                if (Exts[i] == ext && !list.Contains(ext)) { list.Add(ext); break; }
                        }
                    }
                }
                catch { }
            }
            if (list.Count == 0) { for (int i = 0; i < Exts.Length; i++) list.Add(Exts[i]); }
            return list.ToArray();
        }

        public static string QueryStatusJson()
        {
            bool enabled = false;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Root + "\\Classes\\" + ProgId, false))
                    enabled = k != null;
            }
            catch { }
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"ok\":true,\"enabled\":");
            sb.Append(enabled ? "true" : "false");
            sb.Append(",\"defaults\":{");
            for (int i = 0; i < Exts.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(JStr(Exts[i])).Append(':').Append(IsDefault(Exts[i]) ? "true" : "false");
            }
            sb.Append("}}");
            return sb.ToString();
        }

        public static string SetDefaultJson(string json)
        {
            string[] targets = ParseTargetExts(json);
            HashSet<string> wrote = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string ext in targets)
            {
                if (SimulatedFail(ext)) { Program.Log("assoc setdefault simulated fail: " + ext); continue; }
                if (WriteUserChoice(ext)) wrote.Add(ext);
            }
            if (!IsTestMode && wrote.Count > 0)
            {
                try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { }
                Thread.Sleep(250);
            }
            List<string> okList = new List<string>();
            List<string> failList = new List<string>();
            foreach (string ext in targets)
            {
                bool isDef = false;
                if (wrote.Contains(ext))
                {
                    try { isDef = IsDefault(ext); } catch { isDef = false; }
                }
                if (isDef) okList.Add(ext); else failList.Add(ext);
            }
            if (!IsTestMode) { try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } }
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"ok\":true,\"allOk\":").Append(failList.Count == 0 ? "true" : "false");
            sb.Append(",\"ok\":").Append(StrArrayJson(okList));
            sb.Append(",\"fail\":").Append(StrArrayJson(failList)).Append('}');
            Program.Log("assoc setdefault done: ok=" + okList.Count + " fail=" + failList.Count);
            return sb.ToString();
        }

        private static bool SimulatedFail(string ext)
        {
            string s = Environment.GetEnvironmentVariable("TUBI_ASSOC_FAIL_EXTS");
            if (string.IsNullOrEmpty(s)) return false;
            string[] arr = s.Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < arr.Length; i++)
                if (string.Equals(arr[i].Trim(), ext, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string StrArrayJson(List<string> list)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(JStr(list[i]));
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string JStr(string s)
        {
            if (s == null) return "\"\"";
            StringBuilder sb = new StringBuilder("\"");
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            sb.Append('"');
            return sb.ToString();
        }

        private static bool WriteUserChoice(string ext)
        {
            string extDir = FileExtsRoot + "\\" + ext;
            string ucPath = extDir + "\\UserChoice";
            try
            {
                using (RegistryKey dummy = Registry.CurrentUser.CreateSubKey(extDir)) { }
                try
                {
                    using (RegistryKey uk = Registry.CurrentUser.OpenSubKey(ucPath, RegistryKeyPermissionCheck.ReadWriteSubTree, System.Security.AccessControl.RegistryRights.ChangePermissions))
                    {
                        if (uk != null)
                        {
                            System.Security.AccessControl.RegistrySecurity sec = uk.GetAccessControl();
                            System.Security.AccessControl.AuthorizationRuleCollection rules = sec.GetAccessRules(true, false, typeof(System.Security.Principal.SecurityIdentifier));
                            bool mod = false;
                            foreach (System.Security.AccessControl.RegistryAccessRule r in rules)
                            {
                                if (r.AccessControlType == System.Security.AccessControl.AccessControlType.Deny)
                                {
                                    sec.RemoveAccessRule(r);
                                    mod = true;
                                }
                            }
                            if (mod) uk.SetAccessControl(sec);
                        }
                    }
                }
                catch (Exception exAcl) { Program.Log("UserChoice ACL clear note: " + exAcl.Message); }
                try { Registry.CurrentUser.DeleteSubKey(ucPath, false); } catch { }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ucPath))
                {
                    if (k == null) return false;
                    long ft = 0;
                    RegQueryInfoKey(k.Handle.DangerousGetHandle(), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                        IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                        IntPtr.Zero, out ft);
                    DateTime dt = DateTime.FromFileTime(ft);
                    dt = dt.AddTicks(-(dt.Ticks % 600000000L));
                    string regdate = dt.ToFileTime().ToString("x16");
                    string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
                    string hash = ComputeHash(ext.ToLowerInvariant(), sid, ProgId, regdate);
                    k.SetValue("ProgId", ProgId, RegistryValueKind.String);
                    k.SetValue("Hash", hash, RegistryValueKind.String);
                }
                Program.Log("UserChoice written (root=" + FileExtsRoot + "): " + ext + " -> " + ProgId);
                return true;
            }
            catch (Exception ex)
            {
                Program.Log("UserChoice write EX " + ext + ": " + ex.Message);
                return false;
            }
        }

        public static bool IsDefault(string ext)
        {
            if (IsTestMode)
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(FileExtsRoot + "\\" + ext + "\\UserChoice", false))
                    {
                        if (k == null) return false;
                        string pid = Convert.ToString(k.GetValue("ProgId"));
                        return string.Equals(pid, ProgId, StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch { return false; }
            }
            string exe = QueryAssocExecutable(ext);
            if (string.IsNullOrEmpty(exe)) return false;
            return SameExe(exe);
        }

        private static string QueryAssocExecutable(string ext)
        {
            try
            {
                uint len = 0;
                AssocQueryString(0, 2, ext, null, null, ref len);
                if (len == 0) return null;
                StringBuilder sb = new StringBuilder((int)len + 4);
                uint r = AssocQueryString(0, 2, ext, null, sb, ref len);
                if (r != 0) return null;
                return sb.ToString();
            }
            catch { return null; }
        }

        private static bool SameExe(string path)
        {
            try
            {
                string cur = Program.CurrentExePath();
                return string.Equals(Path.GetFullPath(path.Trim()), Path.GetFullPath(cur.Trim()), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string ComputeHash(string ext, string sid, string progid, string regdate)
        {
            string data = (ext + sid + progid + regdate + Experience + "\0").ToLowerInvariant();
            byte[] bytes = Encoding.Unicode.GetBytes(data);
            byte[] md5 = MD5.Create().ComputeHash(bytes);
            byte[] m1 = Sub1(bytes, md5);
            byte[] m2 = Sub2(bytes, md5);
            byte[] raw = new byte[8];
            for (int i = 0; i < 8; i++) raw[i] = (byte)(m1[i] ^ m2[i]);
            return Convert.ToBase64String(raw);
        }

        private static uint[] ToDwords(byte[] data, int length)
        {
            uint[] d = new uint[length];
            for (int i = 0; i < length; i++) d[i] = BitConverter.ToUInt32(data, i * 4);
            return d;
        }

        private static uint[] Md5Dwords(byte[] md5)
        {
            uint[] d = new uint[4];
            for (int i = 0; i < 4; i++) d[i] = BitConverter.ToUInt32(md5, i * 4);
            return d;
        }

        private static byte[] Sub1(byte[] data, byte[] md5)
        {
            unchecked
            {
                byte[] retval = new byte[8];
                uint length = (uint)(((data.Length >> 2 & 1) < 1 ? 1 : 0) + (data.Length >> 2) - 1);
                if (length <= 1 || (length & 1) == 1) return retval;
                uint[] dword_data = ToDwords(data, (int)length);
                uint[] dword_md5 = Md5Dwords(md5);
                uint v5 = 0, v6 = 0;
                uint v7 = (length - 2) >> 1;
                uint v18 = v7++;
                uint v8 = v7;
                uint v19 = v7;
                uint result = 0;
                uint v9 = (dword_md5[1] | 1) + 0x13DB0000u;
                uint v10 = (dword_md5[0] | 1) + 0x69FB0000u;
                uint v11, v12, v13, v14, v15, v16, v17;
                do
                {
                    v11 = dword_data[v6] + result;
                    v6 += 2;
                    v12 = 0x79F8A395u * (v10 * v11 - 0x10FA9605u * (v11 >> 16)) + 0x689B6B9Fu * ((v10 * v11 - 0x10FA9605u * (v11 >> 16)) >> 16);
                    v13 = 0xEA970001u * v12 - 0x3C101569u * (v12 >> 16);
                    v14 = v13 + v5;
                    v15 = v9 * (dword_data[v6 - 1] + v13) - 0x3CE8EC25u * ((dword_data[v6 - 1] + v13) >> 16);
                    result = 0x1EC90001u * (0x59C3AF2Du * v15 - 0x2232E0F1u * (v15 >> 16)) + 0x35BD1EC9u * ((0x59C3AF2Du * v15 - 0x2232E0F1u * (v15 >> 16)) >> 16);
                    v5 = result + v14;
                    v8--;
                } while (v8 != 0);
                if (length - 2 - 2 * v18 == 1)
                {
                    v16 = (dword_data[2 * v19] + result) * v10 - 0x10FA9605u * ((dword_data[2 * v19] + result) >> 16);
                    v17 = 0x39646B9Fu * (v16 >> 16) + 0x28DBA395u * v16 - 0x3C101569u * ((0x689B6B9Fu * (v16 >> 16) + 0x79F8A395u * v16) >> 16);
                    result = 0x35BD1EC9u * ((0x59C3AF2Du * (v17 * v9 - 0x3CE8EC25u * (v17 >> 16)) - 0x2232E0F1u * ((v17 * v9 - 0x3CE8EC25u * (v17 >> 16)) >> 16)) >> 16) + 0x2A18AF2Du * (v17 * v9 - 0x3CE8EC25u * (v17 >> 16)) - 0xFD6BE0F1u * ((v17 * v9 - 0x3CE8EC25u * (v17 >> 16)) >> 16);
                    v5 += result + v17;
                }
                BitConverter.GetBytes(result).CopyTo(retval, 0);
                BitConverter.GetBytes(v5).CopyTo(retval, 4);
                return retval;
            }
        }

        private static byte[] Sub2(byte[] data, byte[] md5)
        {
            unchecked
            {
                byte[] retval = new byte[8];
                uint length = (uint)(((data.Length >> 2 & 1) < 1 ? 1 : 0) + (data.Length >> 2) - 1);
                if (length <= 1 || (length & 1) == 1) return retval;
                uint[] dword_data = ToDwords(data, (int)length);
                uint[] dword_md5 = Md5Dwords(md5);
                uint v5 = 0, v6 = 0, v7 = 0;
                uint v25 = (length - 2) >> 1;
                uint v21 = dword_md5[0] | 1;
                uint v22 = dword_md5[1] | 1;
                uint v23 = 0xB1110000u * v21;
                uint v24 = 0x16F50000u * v22;
                uint v8 = v25 + 1;
                uint v9, v10, v11, v12, v13, v14, v15, v16, v17, v18, v19, v20;
                do
                {
                    v6 += 2;
                    v9 = (dword_data[v6 - 2] + v5) * v23 - 0x30674EEFu * (v21 * (dword_data[v6 - 2] + v5) >> 16);
                    v10 = v9 >> 16;
                    v11 = 0xE9B30000u * v10 + 0x12CEB96Du * ((0x5B9F0000u * v9 - 0x78F7A461u * v10) >> 16);
                    v12 = 0x1D830000u * v11 + 0x257E1D83u * (v11 >> 16);
                    v13 = ((v12 + dword_data[v6 - 1]) * v24 - 0x5D8BE90Bu * ((v22 * (v12 + dword_data[v6 - 1])) >> 16)) >> 16;
                    v14 = (0x96FF0000u * ((v12 + dword_data[v6 - 1]) * v24 - 0x5D8BE90Bu * ((v22 * (v12 + dword_data[v6 - 1])) >> 16)) - 0x2C7C6901u * v13) >> 16;
                    v5 = 0xF2310000u * v14 - 0x405B6097u * ((0x7C932B89u * v14 - 0x5C890000u * v13) >> 16);
                    v7 += v5 + v12;
                    v8--;
                } while (v8 != 0);
                if (length - 2 - 2 * v25 == 1)
                {
                    v15 = 0xB1110000u * v21 * (dword_data[2 * (v25 + 1)] + v5) - 0x30674EEFu * (v21 * (dword_data[2 * (v25 + 1)] + v5) >> 16);
                    v16 = v15 >> 16;
                    v17 = (0x5B9F0000u * v15 - 0x78F7A461u * (v15 >> 16)) >> 16;
                    v18 = 0x257E1D83u * ((0xE9B30000u * v16 + 0x12CEB96Du * v17) >> 16) + 0x3BC70000u * v17;
                    v19 = (0x16F50000u * v18 * v22 - 0x5D8BE90Bu * (v18 * v22 >> 16)) >> 16;
                    v20 = (0x96FF0000u * (0x16F50000u * v18 * v22 - 0x5D8BE90Bu * (v18 * v22 >> 16)) - 0x2C7C6901u * v19) >> 16;
                    v5 = 0xF2310000u * v20 - 0x405B6097u * ((0x7C932B89u * v20 - 0x5C890000u * v19) >> 16);
                    v7 += v5 + v18;
                }
                BitConverter.GetBytes(v5).CopyTo(retval, 0);
                BitConverter.GetBytes(v7).CopyTo(retval, 4);
                return retval;
            }
        }
        private const string ProgId = "Tubi.Image";
        private const string AppExe = "图比.exe";
        private const string AppDisplay = "图比";
        private const string CapKey = "图比\\Capabilities";

        private static string Root
        {
            get
            {
                string t = Environment.GetEnvironmentVariable("TUBI_ASSOC_TEST_ROOT");
                if (string.IsNullOrEmpty(t)) return "Software";
                return t.Trim('\\');
            }
        }

        public static void Enable(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return;
            try
            {
                string cls = Root + "\\Classes";
                string quoted = "\"" + exePath + "\"";
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(cls + "\\" + ProgId))
                {
                    if (k != null) k.SetValue("", "图比图片");
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(cls + "\\" + ProgId + "\\DefaultIcon"))
                {
                    if (k != null) k.SetValue("", quoted + ",0");
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(cls + "\\" + ProgId + "\\shell\\open\\command"))
                {
                    if (k != null) k.SetValue("", quoted + " \"%1\"");
                }

                string appKey = cls + "\\Applications\\" + AppExe;
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(appKey))
                {
                    if (k != null)
                    {
                        k.SetValue("", AppDisplay);
                        k.SetValue("FriendlyAppName", AppDisplay);
                    }
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(appKey + "\\DefaultIcon"))
                {
                    if (k != null) k.SetValue("", quoted + ",0");
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(appKey + "\\shell\\open\\command"))
                {
                    if (k != null) k.SetValue("", quoted + " \"%1\"");
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(appKey + "\\SupportedTypes"))
                {
                    if (k != null)
                    {
                        for (int i = 0; i < Exts.Length; i++) k.SetValue(Exts[i], "");
                    }
                }

                for (int i = 0; i < Exts.Length; i++)
                {
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(cls + "\\" + Exts[i] + "\\OpenWithProgids"))
                    {
                        if (k != null) k.SetValue(ProgId, new byte[0], RegistryValueKind.None);
                    }
                }

                string cap = Root + "\\" + CapKey;
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(cap))
                {
                    if (k != null)
                    {
                        k.SetValue("ApplicationName", AppDisplay);
                        k.SetValue("ApplicationDescription", "图比 — 看图与图片对比");
                        k.SetValue("ApplicationIcon", quoted + ",0");
                    }
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(cap + "\\FileAssociations"))
                {
                    if (k != null)
                    {
                        for (int i = 0; i < Exts.Length; i++) k.SetValue(Exts[i], ProgId);
                    }
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Root + "\\RegisteredApplications"))
                {
                    if (k != null) k.SetValue(AppDisplay, cap);
                }
                Program.Log("assoc enabled: " + exePath + " (root=" + Root + ")");
            }
            catch (Exception ex)
            {
                Program.Log("assoc enable EX: " + ex.Message);
            }
        }

        public static void Disable()
        {
            try
            {
                string cls = Root + "\\Classes";
                try { Registry.CurrentUser.DeleteSubKeyTree(cls + "\\" + ProgId, false); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(cls + "\\Applications\\" + AppExe, false); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(Root + "\\" + CapKey.Replace("\\Capabilities", ""), false); } catch { }
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Root + "\\RegisteredApplications", true))
                    {
                        if (k != null) k.DeleteValue(AppDisplay, false);
                    }
                }
                catch { }
                for (int i = 0; i < Exts.Length; i++)
                {
                    try
                    {
                        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(cls + "\\" + Exts[i] + "\\OpenWithProgids", true))
                        {
                            if (k != null) k.DeleteValue(ProgId, false);
                        }
                    }
                    catch { }
                }
                Program.Log("assoc disabled (root=" + Root + ")");
            }
            catch (Exception ex)
            {
                Program.Log("assoc disable EX: " + ex.Message);
            }
        }
    }
}
