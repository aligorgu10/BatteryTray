using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace BatteryTray.Tray;

/// <summary>Göstergedeki bir cihaz: simge + yüzde yazısı.</summary>
public sealed record WidgetItem(DeviceKind Kind, IconState State, int? Percent);

/// <summary>
/// Görev çubuğunun içinde, ^ okunun hemen solunda duran küçük gösterge: "🎧 30%  🖱 93%".
/// Görev çubuğunun alt penceresi olarak eklenir: görev çubuğuyla birlikte gizlenir/görünür,
/// tam ekran oyunlarda görev çubuğuyla birlikte kaybolur. Saydam arka planlıdır.
/// </summary>
public sealed class TaskbarWidget : NativeWindow, IDisposable
{
    private const string GlyphFont = "Segoe Fluent Icons";
    private const string GlyphFontOld = "Segoe MDL2 Assets"; // Windows 10
    private const char HeadphoneGlyph = '', MouseGlyph = '';

    private readonly System.Windows.Forms.Timer _layoutTimer = new() { Interval = 1000 };
    private IntPtr _taskbar, _tooltip;
    private List<WidgetItem> _items = new();
    private string _tipText = "";
    private bool _hover, _attached;
    private Rectangle _lastTray, _lastTaskbar;
    private Size _size;

    /// <summary>Göstergeye sağ veya sol tıklandı.</summary>
    public event Action? MenuRequested;

    public TaskbarWidget()
    {
        _layoutTimer.Tick += (_, _) => KeepInPlace();
    }

    public bool IsShown => _attached;

    /// <summary>Göstergeyi görev çubuğuna ekler. Görev çubuğu bulunamazsa false.</summary>
    public bool Attach()
    {
        if (_attached) return true;
        _taskbar = FindWindow("Shell_TrayWnd", null);
        if (_taskbar == IntPtr.Zero) return false;

        if (Handle == IntPtr.Zero)
        {
            CreateHandle(new CreateParams
            {
                Caption = "BatteryTrayWidget",
                Style = unchecked((int)WS_POPUP),
                ExStyle = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            });
            CreateTooltip();
        }
        // Görev çubuğunun alt penceresi yap
        SetWindowLong(Handle, GWL_STYLE, unchecked((int)(WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS)));
        SetParent(Handle, _taskbar);
        _attached = true;
        _lastTray = _lastTaskbar = Rectangle.Empty;
        Render();
        KeepInPlace();
        _layoutTimer.Start();
        return true;
    }

    public void Detach()
    {
        if (!_attached) return;
        _layoutTimer.Stop();
        ShowWindow(Handle, SW_HIDE);
        SetParent(Handle, IntPtr.Zero);
        _attached = false;
    }

    /// <summary>Explorer yeniden başladı: yeni görev çubuğuna tekrar ekle.</summary>
    public void Reattach()
    {
        if (!_attached) return;
        _attached = false;
        Attach();
    }

    public void Update(List<WidgetItem> items, string tooltip)
    {
        _items = items;
        _tipText = tooltip;
        UpdateTooltipText();
        if (_attached) { Render(); KeepInPlace(force: true); }
    }

    /// <summary>Tema veya ekran ölçeği değişti.</summary>
    public void Refresh()
    {
        if (_attached) { Render(); KeepInPlace(force: true); }
    }

    // ===================== Yerleşim =====================

    /// <summary>Tepsi bölgesinin (^ oku, simgeler, saat) hemen soluna yerleşir.</summary>
    private void KeepInPlace(bool force = false)
    {
        if (!_attached) return;
        if (!IsWindow(_taskbar)) { Reattach(); return; }

        GetWindowRect(_taskbar, out var tbr);
        var tray = FindWindowEx(_taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray == IntPtr.Zero) return;
        GetWindowRect(tray, out var trr);
        var taskbarRect = Rectangle.FromLTRB(tbr.L, tbr.T, tbr.R, tbr.B);
        var trayRect = Rectangle.FromLTRB(trr.L, trr.T, trr.R, trr.B);
        if (!force && taskbarRect == _lastTaskbar && trayRect == _lastTray) return;

        bool sizeChanged = _lastTaskbar.Height != taskbarRect.Height;
        _lastTaskbar = taskbarRect;
        _lastTray = trayRect;
        if (sizeChanged) Render();

        // Görev çubuğunun içindeki konum (piksel)
        int x = trayRect.Left - taskbarRect.Left - _size.Width - Scale(2);
        int y = (taskbarRect.Height - _size.Height) / 2;
        SetWindowPos(Handle, HWND_TOP, Math.Max(0, x), Math.Max(0, y), _size.Width, _size.Height,
            SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private float Dpi => _taskbar != IntPtr.Zero ? GetDpiForWindow(_taskbar) / 96f : 1f;
    private int Scale(float v) => (int)Math.Round(v * Dpi);

    // ===================== Çizim =====================

    private void Render()
    {
        if (Handle == IntPtr.Zero) return;
        float s = Dpi;
        int height = _lastTaskbar.Height > 0 ? _lastTaskbar.Height : Scale(48);
        int pad = Scale(8), gap = Scale(5), between = Scale(12);
        bool light = IconRenderer.TaskbarIsLight();

        using var glyphFont = MakeFont(GlyphFont, GlyphFontOld, 16 * s);
        using var textFont = MakeFont("Segoe UI Variable Text", "Segoe UI", 12 * s);
        using var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;

        // Önce genişliği ölç
        var parts = new List<(string Glyph, string Text, Color Color, float GW, float TW)>();
        using (var tmp = new Bitmap(1, 1))
        using (var mg = Graphics.FromImage(tmp))
        {
            mg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            foreach (var it in _items)
            {
                string glyph = (it.Kind == DeviceKind.Headset ? HeadphoneGlyph : MouseGlyph).ToString();
                string text = it.Percent is int p && it.State != IconState.Offline ? $"{p}%" : "—";
                float gw = mg.MeasureString(glyph, glyphFont, 1000, fmt).Width;
                float tw = mg.MeasureString(text, textFont, 1000, fmt).Width;
                parts.Add((glyph, text, ColorFor(it.State, light), gw, tw));
            }
        }
        float content = parts.Sum(p => p.GW + gap + p.TW) + Math.Max(0, parts.Count - 1) * between;
        int width = Math.Max(Scale(24), (int)Math.Ceiling(content) + 2 * pad);
        int h = height - Scale(8); // üstte/altta biraz boşluk (fare üstüne gelince çıkan zemin için)
        _size = new Size(width, h);

        // 1) Simgeler ve yazılar ayrı bir katmana
        using var layer = new Bitmap(width, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(layer))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias; // Windows'un yazıları gibi: ızgaraya oturtmadan, yumuşak

            float x = pad;
            foreach (var p in parts)
            {
                using var brush = new SolidBrush(p.Color);
                var gs = g.MeasureString(p.Glyph, glyphFont, 1000, fmt);
                g.DrawString(p.Glyph, glyphFont, brush, x, (h - gs.Height) / 2f, fmt);
                x += p.GW + gap;
                var ts = g.MeasureString(p.Text, textFont, 1000, fmt);
                g.DrawString(p.Text, textFont, brush, x, (h - ts.Height) / 2f - s * 0.5f, fmt);
                x += p.TW + between;
            }
        }
        Thicken(layer);

        // 2) Zemin (fare üstündeyken) + katman
        using var bmp = new Bitmap(width, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(1, 0, 0, 0)); // neredeyse görünmez: fare tıklamalarını yakalasın
            if (_hover)
            {
                using var hb = new SolidBrush(light ? Color.FromArgb(18, 0, 0, 0) : Color.FromArgb(22, 255, 255, 255));
                using var path = RoundedRect(new RectangleF(0, 0, width, h), 5 * s);
                g.FillPath(hb, path);
            }
            g.DrawImageUnscaled(layer, 0, 0);
        }
        Present(bmp);
    }

    /// <summary>
    /// Kenar yumuşatmasını Windows'un yazı çizimine benzetir (gamma 1.8): ince ve gri görünmek yerine
    /// saat ve diğer simgelerle aynı dolgunlukta görünür.
    /// </summary>
    private static readonly byte[] AlphaCurve = Enumerable.Range(0, 256)
        .Select(a => (byte)Math.Round(255 * Math.Pow(a / 255.0, 1 / 1.8))).ToArray();

    private static void Thicken(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var px = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            for (int i = 3; i < px.Length; i += 4) px[i] = AlphaCurve[px[i]];
            Marshal.Copy(px, 0, data.Scan0, px.Length);
        }
        finally { bmp.UnlockBits(data); }
    }

    private static Color ColorFor(IconState state, bool light) => state switch
    {
        IconState.Charging => Color.FromArgb(0x4A, 0xDE, 0x80),
        IconState.Low => Color.FromArgb(0xFF, 0x4D, 0x4D),
        IconState.Offline => light ? Color.FromArgb(120, 0, 0, 0) : Color.FromArgb(120, 255, 255, 255),
        _ => light ? Color.Black : Color.White,
    };

    private static Font MakeFont(string name, string fallback, float px)
    {
        using var test = new Font(name, px, GraphicsUnit.Pixel);
        return test.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            ? new Font(name, px, GraphicsUnit.Pixel)
            : new Font(fallback, px, GraphicsUnit.Pixel);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Saydam resmi pencereye basar (piksel piksel saydamlık).</summary>
    private void Present(Bitmap bmp)
    {
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screenDc);
        var hBmp = bmp.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(memDc, hBmp);
        try
        {
            var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
            var src = new POINT();
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
            UpdateLayeredWindow(Handle, screenDc, IntPtr.Zero, ref size, memDc, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(hBmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // ===================== Fare =====================

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_MOUSEMOVE when !_hover:
                _hover = true;
                var tme = new TRACKMOUSEEVENT { cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = Handle };
                TrackMouseEvent(ref tme);
                Render();
                break;
            case WM_MOUSELEAVE:
                _hover = false;
                Render();
                break;
            case WM_LBUTTONUP:
            case WM_RBUTTONUP:
                MenuRequested?.Invoke();
                return;
            case WM_MOUSEACTIVATE:
                m.Result = (IntPtr)MA_NOACTIVATE; // tıklayınca odak almasın
                return;
        }
        base.WndProc(ref m);
    }

    // ===================== İpucu yazısı (üzerine gelince) =====================

    private void CreateTooltip()
    {
        _tooltip = CreateWindowEx(WS_EX_TOPMOST, "tooltips_class32", null, TTS_NOPREFIX | TTS_ALWAYSTIP,
            0, 0, 0, 0, Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_tooltip == IntPtr.Zero) return;
        var ti = NewToolInfo();
        SendMessage(_tooltip, TTM_ADDTOOL, IntPtr.Zero, ref ti);
        SendMessage(_tooltip, TTM_SETMAXTIPWIDTH, IntPtr.Zero, (IntPtr)400); // çok satırlı olabilsin
    }

    private void UpdateTooltipText()
    {
        if (_tooltip == IntPtr.Zero) return;
        var ti = NewToolInfo();
        SendMessage(_tooltip, TTM_UPDATETIPTEXT, IntPtr.Zero, ref ti);
    }

    private TOOLINFO NewToolInfo() => new()
    {
        cbSize = Marshal.SizeOf<TOOLINFO>(),
        uFlags = TTF_IDISHWND | TTF_SUBCLASS,
        hwnd = Handle,
        uId = Handle,
        lpszText = _tipText,
    };

    public void Dispose()
    {
        _layoutTimer.Dispose();
        if (_tooltip != IntPtr.Zero) DestroyWindow(_tooltip);
        if (Handle != IntPtr.Zero)
        {
            SetParent(Handle, IntPtr.Zero);
            DestroyHandle();
        }
    }

    // ===================== Windows =====================
    private const uint WS_POPUP = 0x80000000, WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPSIBLINGS = 0x04000000;
    private const int WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
    private const int GWL_STYLE = -16, SW_HIDE = 0;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    private const int WM_MOUSEMOVE = 0x200, WM_LBUTTONUP = 0x202, WM_RBUTTONUP = 0x205, WM_MOUSELEAVE = 0x2A3, WM_MOUSEACTIVATE = 0x21;
    private const int MA_NOACTIVATE = 3;
    private const uint TME_LEAVE = 2;
    private const int TTS_ALWAYSTIP = 1, TTS_NOPREFIX = 2;
    private const uint TTF_IDISHWND = 1, TTF_SUBCLASS = 0x10;
    private const int TTM_ADDTOOL = 0x0432, TTM_UPDATETIPTEXT = 0x0439, TTM_SETMAXTIPWIDTH = 0x0418; // Unicode sürümleri

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TOOLINFO
    {
        public int cbSize; public uint uFlags; public IntPtr hwnd; public IntPtr uId; public RECT rect;
        public IntPtr hinst; [MarshalAs(UnmanagedType.LPWStr)] public string lpszText; public IntPtr lParam; public IntPtr lpReserved;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, IntPtr pptDst, ref SIZE size, IntPtr src,
        ref POINT pptSrc, int key, ref BLENDFUNCTION blend, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int ex, string cls, string? title, int style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref TOOLINFO l);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}
