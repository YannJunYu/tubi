using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: AssemblyTitle("图比")]
[assembly: AssemblyDescription("图比 v1.7 · 图片滑动对比")]
[assembly: AssemblyProduct("图比")]
[assembly: AssemblyCompany("图比")]
[assembly: AssemblyCopyright("Copyright © 2026 图比")]
[assembly: AssemblyVersion("1.7.0.0")]
[assembly: AssemblyFileVersion("1.7.0.0")]
[assembly: AssemblyInformationalVersion("v1.7")]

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
        public const string AppVersion = "1.7";
        public const string WindowTitle = "图比 v1.7";
        internal const string SingleInstanceName = "TubiCompare.Desktop.SingleInstance";

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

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
            try { if (!Directory.Exists(LocalRoot)) Directory.CreateDirectory(LocalRoot); File.WriteAllText(Path.Combine(LocalRoot, "startup.log"), ""); } catch { }
            Log("run start, version=" + AppVersion + ", clr=" + Environment.Version);
            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceName, out createdNew))
            {
                if (!createdNew)
                {
                    ActivateExisting();
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += OnThreadException;
                Application.Run(new MainForm());
                GC.KeepAlive(mutex);
            }
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            MessageBox.Show("程序遇到了一点问题：\r\n" + e.Exception.Message, WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private static void ActivateExisting()
        {
            Process[] procs = Process.GetProcesses();
            for (int i = 0; i < procs.Length; i++)
            {
                try
                {
                    Process p = procs[i];
                    if (p.Id == Process.GetCurrentProcess().Id) continue;
                    string title = p.MainWindowTitle;
                    if (!string.IsNullOrEmpty(title) && title.StartsWith(AppName, StringComparison.Ordinal) && p.MainWindowHandle != IntPtr.Zero)
                    {
                        if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);
                        SetForegroundWindow(p.MainWindowHandle);
                        break;
                    }
                }
                catch { }
            }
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
            string tmp = path + ".tmp";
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
        private WebView2 web;
        private readonly Label splash;
        private bool isFullScreen;
        private FormBorderStyle savedBorder;
        private FormWindowState savedState;
        private Rectangle savedBounds;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public MainForm()
        {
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
            web.Dock = DockStyle.Fill;
            web.DefaultBackgroundColor = Color.FromArgb(11, 13, 18);
            web.AllowExternalDrop = true;

            Controls.Add(web);
            Controls.Add(splash);
            splash.BringToFront();
            Load += OnFormLoad;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTitleBarTheme(true);
        }

        // 页面切换黑色 / 白色皮肤时，同步窗口标题栏与窗体底色
        private void ApplyTitleBarTheme(bool dark)
        {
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
            web.Dock = DockStyle.Fill;
            web.DefaultBackgroundColor = Color.FromArgb(11, 13, 18);
            web.AllowExternalDrop = true;
            Controls.Add(web);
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
                }
                else
                {
                    FormBorderStyle = savedBorder;
                    WindowState = FormWindowState.Normal;
                    Bounds = savedBounds;
                    if (savedState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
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
    }
}
