using System;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using H = System.IntPtr;

// Hosts the Encrust workbench window inside a WinForms panel instead of letting it
// float as a separate top-level window. Encrust is an egui/wgpu app built with no
// system decorations on Windows, so reparenting its client area is reliable: egui
// draws its own chrome and wgpu renders into whatever the client area becomes.
internal sealed class EncrustEmbed {
    const string User32 = "user32.dll";
    const int GWL_STYLE = -16;
    const long WS_CHILD = 0x40000000L;
    const long WS_POPUP = 0x80000000L;
    const long WS_CLIPSIBLINGS = 0x04000000L;
    const long WS_CLIPCHILDREN = 0x02000000L;
    const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020;

    [DllImport(User32, SetLastError = true)] static extern H SetParent(H child, H parent);
    // user32.dll only exports the W/A-suffixed names; DllImport's default lookup
    // of the bare "GetWindowLongPtr" throws EntryPointNotFoundException at runtime.
    [DllImport(User32, EntryPoint = "GetWindowLongPtrW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr GetWindowLongPtr(H h, int index);
    [DllImport(User32, EntryPoint = "SetWindowLongPtrW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetWindowLongPtr(H h, int index, IntPtr value);
    [DllImport(User32, SetLastError = true)] static extern bool MoveWindow(H h, int x, int y, int w, int ht, bool repaint);
    [DllImport(User32, SetLastError = true)] static extern bool SetWindowPos(H h, H after, int x, int y, int w, int ht, uint flags);
    [DllImport(User32)] static extern bool IsWindow(H h);
    [DllImport(User32)] static extern H GetParent(H h);
    [DllImport(User32)] static extern uint GetWindowThreadProcessId(H h, out uint pid);
    [DllImport(User32)] static extern bool EnumWindows(EnumProc cb, H param);
    [DllImport(User32)] static extern bool IsWindowVisible(H h);
    [DllImport(User32)] static extern bool GetWindowRect(H h, out RECT rect);
    [DllImport(User32, CharSet = CharSet.Unicode)] static extern int GetWindowText(H h, StringBuilder text, int max);
    delegate bool EnumProc(H h, H param);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    readonly Control host;
    readonly Action<string> log;
    Process process;
    H window = H.Zero;
    H oldParent = H.Zero;
    long oldStyle;
    readonly System.Windows.Forms.Timer pump = new System.Windows.Forms.Timer { Interval = 120 };
    bool closing, disposed;
    readonly Stopwatch startup = new Stopwatch();
    RECT oldRect;
    public bool Active { get { return process != null; } }
    public bool Embedded { get { return window != H.Zero && IsWindow(window); } }
    public event Action Detached;

    public EncrustEmbed(Control host, Action<string> log) {
        this.host = host;
        this.log = log;
        pump.Tick += Tick;
    }

    // Starts Encrust with the given STL and reparents its window into host.
    public void Embed(string exe, string stl, string workingDir, string language) {
        Embed(exe, new[]{stl}, workingDir, language);
    }
    // Starts Encrust with several STLs, passed in one launch so they share one plate.
    public void Embed(string exe, string[] stls, string workingDir, string language) {
        if(disposed)throw new ObjectDisposedException("EncrustEmbed");
        if (Active) return;
        if(stls==null||stls.Length==0)throw new FileNotFoundException("没有可送入 Encrust 的 STL。");
        closing=false;lastW=lastH=-1;
        var info = new ProcessStartInfo(exe, string.Join(" ",stls.Select(EncrustBridge.Quote))) {
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            CreateNoWindow = false
        };
        Ring.CleanEnv(info);
        var config=Path.Combine(Batch.Home,"用户配置","Encrust");
        Directory.CreateDirectory(config);
        info.EnvironmentVariables["ENCRUST_PROFILE_DIR"]=Path.Combine(config,"profiles");
        info.EnvironmentVariables["TEMP"]=info.EnvironmentVariables["TMP"]=Path.Combine(Batch.Home,"草稿");
        Directory.CreateDirectory(info.EnvironmentVariables["TEMP"]);
        info.EnvironmentVariables["JCD_UI_LANGUAGE"] = language;
        process = Process.Start(info);
        if (process == null) throw new IOException("Encrust 启动失败。");
        startup.Restart();
        pump.Start();
        log("Encrust 正在启动，准备嵌入到本窗口…");
    }

    void Tick(object sender, EventArgs e) {
        if (closing) return;
        try {
        if (process == null || process.HasExited) { Complete(); return; }
        if (window == H.Zero) {
            H found = FindWindow(process.Id);
            if (found == H.Zero) {
                if(startup.Elapsed.TotalSeconds>=45){log("Encrust 启动等待超时，保留独立进程。");Complete();}
                return;
            }
            if (!Reparent(found)) {
                log("Encrust 窗口嵌入失败，改用独立窗口。");
                Complete();
                return;
            }
            window = found;
            log("已将 Encrust 工作台固定到本窗口。");
        }
        if (!IsWindow(window)) { Complete(); return; }
        Fit();
        } catch(Exception ex) {
            log("Encrust 嵌入状态异常："+ex.Message);
            try { Complete(); } catch(Exception restore) { log("窗口恢复失败："+restore.Message); }
        }
    }
    void Complete(){Detach(false);if(Detached!=null)Detached();}

    H FindWindow(int pid) {
        H result = H.Zero, fallback = H.Zero;
        EnumWindows(delegate(H h, H p) {
            uint owner;
            GetWindowThreadProcessId(h, out owner);
            if (owner != (uint)pid || !IsWindowVisible(h)) return true;
            // winit also creates a tiny 15x15 "Winit Thread Event Target" helper.
            // Skip it; prefer the real window by requiring a reasonable client size.
            RECT r;
            if (!GetWindowRect(h, out r)) return true;
            int w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (w < 200 || ht < 200) return true;
            if (fallback == H.Zero) fallback = h;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            if (sb.Length > 0) { result = h; return false; } // window with a title wins
            return true;
        }, H.Zero);
        if (result != H.Zero) return result;
        return fallback;
    }

    bool Reparent(H h) {
        oldParent=GetParent(h);
        if(!GetWindowRect(h,out oldRect))return false;
        oldStyle = GetWindowLongPtr(h, GWL_STYLE).ToInt64() & 0xffffffffL;
        window=h;
        try {
            long style = (oldStyle & ~WS_POPUP) | WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN;
            SetWindowLongPtr(h, GWL_STYLE, new IntPtr(style));
            if((GetWindowLongPtr(h,GWL_STYLE).ToInt64() & 0xffffffffL)!=style)throw new Win32Exception("无法设置子窗口样式。");
            SetParent(h, host.Handle);
            if(GetParent(h)!=host.Handle)throw new Win32Exception("无法设置宿主窗口。");
            if(!SetWindowPos(h, H.Zero, 0, 0, host.ClientSize.Width, host.ClientSize.Height,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED))throw new Win32Exception(Marshal.GetLastWin32Error());
            lastW=lastH=-1;Fit();
            return true;
        } catch (Exception) { RestoreWindow();window=H.Zero;return false; }
    }

    int lastW = -1, lastH = -1;
    public void Fit() {
        if (window == H.Zero || !IsWindow(window) || host.IsDisposed) return;
        int w = host.ClientSize.Width, h = host.ClientSize.Height;
        // 只有尺寸真正变化时才 MoveWindow。每帧无条件重设会让 egui 反复重排，
        // 干扰卡片边缘的拖动（原版面板宽度可拖、可双击复位）。
        if (w == lastW && h == lastH) return;
        if(w<=0||h<=0)return;
        if(!MoveWindow(window, 0, 0, w, h, true))throw new Win32Exception(Marshal.GetLastWin32Error());
        lastW = w; lastH = h;
    }

    // Always preserves the independent process, including unsaved projects.
    public void Detach(bool killProcess) {
        if (closing) return;
        closing = true;
        pump.Stop();
        try {
            RestoreWindow();
            window=H.Zero;oldParent=H.Zero;lastW=lastH=-1;startup.Reset();
            if(process!=null){process.Dispose();process=null;}
        } finally { closing=false; }
    }
    void RestoreWindow(){
        if (window != H.Zero && IsWindow(window)) {
                SetWindowLongPtr(window, GWL_STYLE, new IntPtr(oldStyle));
                SetParent(window, oldParent == H.Zero ? H.Zero : oldParent);
                if(GetParent(window)!=oldParent||(GetWindowLongPtr(window,GWL_STYLE).ToInt64() & 0xffffffffL)!=oldStyle)
                    throw new Win32Exception("无法恢复 Encrust 独立窗口，已保留进程。");
                if(!SetWindowPos(window,H.Zero,oldRect.Left,oldRect.Top,oldRect.Right-oldRect.Left,oldRect.Bottom-oldRect.Top,
                    SWP_NOZORDER|SWP_FRAMECHANGED))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Dispose() {
        if(disposed)return;
        Detach(false);
        pump.Dispose();
        disposed=true;
    }
}
