using System;
using System.Drawing;
using System.Windows.Forms;

// 标题栏「微信：13480743344」悬停显示二维码。
// 独立消息过滤器实现，不改动主窗体任何现有控件、样式或流程。
internal sealed class QrHover : IMessageFilter {
    const int WM_NCMOUSEMOVE = 0x00A0, WM_NCMOUSELEAVE = 0x02A2,
              WM_MOUSEMOVE = 0x0200, WM_MOUSELEAVE = 0x02A3,
              WM_LBUTTONDOWN = 0x0201, WM_NCLBUTTONDOWN = 0x00A1;
    const string Number = "13480743344";
    static QrHover instance;
    readonly QrPopup popup;
    bool shown;

    internal static void Install() {
        if (instance == null) instance = new QrHover();
    }

    QrHover() {
        popup = new QrPopup();
        Application.AddMessageFilter(this);
    }

    static bool IsMainOrChild(IntPtr h) {
        Control c = Control.FromHandle(h);
        for (Control x = c; x != null; x = x.Parent) if (x is MainForm) return true;
        return false;
    }

    public bool PreFilterMessage(ref Message m) {
        try {
            if (m.Msg == WM_NCMOUSEMOVE && IsMainOrChild(m.HWnd)) {
                Form form = FindMain();
                if (form == null || form.IsDisposed || form.WindowState == FormWindowState.Minimized) { Hide(); return false; }
                long lp = m.LParam.ToInt64();
                Point screen = new Point(unchecked((short)(lp & 0xffff)), unchecked((short)((lp >> 16) & 0xffff)));
                Check(form, screen);
                return false;
            }
            if (m.Msg == WM_NCMOUSELEAVE || m.Msg == WM_MOUSELEAVE ||
                m.Msg == WM_LBUTTONDOWN || m.Msg == WM_NCLBUTTONDOWN) {
                if (IsMainOrChild(m.HWnd)) Hide();
                return false;
            }
            if (m.Msg == WM_MOUSEMOVE && IsMainOrChild(m.HWnd)) Hide();
        } catch { }
        return false;
    }

    static Form FindMain() {
        foreach (Form f in Application.OpenForms) if (f is MainForm && !f.IsDisposed) return f;
        return null;
    }

    void Check(Form form, Point screen) {
        Point client = form.PointToClient(screen);
        int cap = SystemInformation.CaptionHeight + 4;
        if (client.Y >= 0 || client.Y < -cap) { Hide(); return; }
        string title = form.Text;
        int idx = title.LastIndexOf(Number, StringComparison.Ordinal);
        if (idx < 0) { Hide(); return; }
        using (Graphics g = form.CreateGraphics()) {
            Font font = SystemFonts.CaptionFont;
            Size prefix = TextRenderer.MeasureText(g, title.Substring(0, idx), font,
                new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            Size num = TextRenderer.MeasureText(g, Number, font,
                new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
            int end = TextStart(form) + prefix.Width + num.Width;
            // 数字末尾附近即命中；向前放宽以容纳字体/图标起点的系统差异。
            if (client.X >= end - num.Width - 26 && client.X <= end + 14) Show(form, screen);
            else Hide();
        }
    }

    static int TextStart(Form form) {
        int x = SystemInformation.BorderSize.Width + 4;
        if (form.ShowIcon) x += SystemInformation.SmallIconSize.Width + 6;
        return x;
    }

    void Show(Form form, Point screen) {
        if (!shown) { popup.Show(); shown = true; }
        int w = popup.Width, h = popup.Height;
        Rectangle area = Screen.FromHandle(form.Handle).WorkingArea;
        int x = Math.Max(area.Left, Math.Min(screen.X - w / 2, area.Right - w));
        int y = Math.Max(area.Top, Math.Min(screen.Y + SystemInformation.CaptionHeight + 6, area.Bottom - h));
        if (popup.Location.X != x || popup.Location.Y != y) popup.Location = new Point(x, y);
    }

    void Hide() {
        if (!shown) return;
        shown = false;
        popup.Hide();
    }

    sealed class QrPopup : Form {
        internal QrPopup() {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.White;
            Padding = new Padding(8);
            ClientSize = new Size(276, 266);
            PictureBox pic = new PictureBox {
                Image = Brand.WechatQr(), SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill
            };
            Controls.Add(pic);
            Paint += delegate(object sender, PaintEventArgs e) {
                using (Pen pen = new Pen(Color.FromArgb(214, 220, 228)))
                    e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
    }
}
