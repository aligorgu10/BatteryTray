using System.Drawing;
using System.Runtime.InteropServices;

namespace BatteryTray.Tray;

/// <summary>
/// Sistem tepsisindeki bir simge (Windows'un Shell_NotifyIcon fonksiyonuyla).
/// WinForms'un NotifyIcon'u yerine bu kullanılıyor çünkü bildirimleri SESSİZ gösterebilmek gerekiyor:
/// uyarı sesini program kendisi çalıyor (kullanıcının seçtiği ses), Windows'unki ile üst üste binmesin.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly MessageWindow _window;
    private readonly uint _id;
    private bool _added;
    private Icon? _icon;
    private string _tooltip = "";

    /// <summary>Simgeye sağ veya sol tıklandı (ekran koordinatı ile).</summary>
    public event Action<Point>? MenuRequested;

    public TrayIcon(MessageWindow window, uint id)
    {
        _window = window;
        _id = id;
        _window.TrayMessage += OnTrayMessage;
        _window.TaskbarCreated += () => { if (_added) { _added = false; Show(); } }; // Explorer yeniden başladı
    }

    public bool Visible => _added;

    /// <summary>Simgeyi ve üzerine gelince çıkan yazıyı günceller. Eski simge silinir.</summary>
    public void Update(Icon icon, string tooltip)
    {
        var old = _icon;
        _icon = icon;
        _tooltip = tooltip.Length > 127 ? tooltip[..127] : tooltip;
        if (_added) Call(NIM_MODIFY, NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        IconRenderer.Destroy(old);
    }

    public void Show()
    {
        if (_added || _icon == null) return;
        _added = Call(NIM_ADD, NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        if (_added)
        {
            var d = NewData(0);
            d.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIcon(NIM_SETVERSION, ref d);
        }
    }

    public void Hide()
    {
        if (!_added) return;
        Call(NIM_DELETE, 0);
        _added = false;
    }

    /// <summary>Küçük Windows bildirimi gösterir (sessiz; sesi program ayrıca çalar).</summary>
    public void Notify(string title, string text, bool warning)
    {
        if (!_added) return;
        var d = NewData(NIF_INFO);
        d.szInfoTitle = title.Length > 63 ? title[..63] : title;
        d.szInfo = text.Length > 255 ? text[..255] : text;
        d.dwInfoFlags = (warning ? NIIF_WARNING : NIIF_INFO) | NIIF_NOSOUND;
        Shell_NotifyIcon(NIM_MODIFY, ref d);
    }

    public void Dispose()
    {
        Hide();
        IconRenderer.Destroy(_icon);
        _icon = null;
    }

    private void OnTrayMessage(uint id, uint evt, Point anchor)
    {
        if (id != _id) return;
        // Sürüm 4: sağ tık = WM_CONTEXTMENU, sol tık = NIN_SELECT, klavye = NIN_KEYSELECT
        if (evt is WM_CONTEXTMENU or NIN_SELECT or NIN_KEYSELECT)
            MenuRequested?.Invoke(anchor);
    }

    private bool Call(uint message, uint flags)
    {
        var d = NewData(flags);
        return Shell_NotifyIcon(message, ref d);
    }

    private NOTIFYICONDATA NewData(uint flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _window.Handle,
        uID = _id,
        uFlags = flags,
        uCallbackMessage = MessageWindow.TrayCallback,
        hIcon = _icon?.Handle ?? IntPtr.Zero,
        szTip = _tooltip,
        szInfo = "",
        szInfoTitle = "",
    };

    // ----- Windows -----
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    private const uint NIIF_INFO = 1, NIIF_WARNING = 2, NIIF_NOSOUND = 0x10;
    private const uint NOTIFYICON_VERSION_4 = 4;
    private const uint WM_CONTEXTMENU = 0x007B, NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
}

/// <summary>
/// Görünmez pencere: tepsi simgelerinin tıklama mesajlarını ve "görev çubuğu yeniden oluşturuldu" haberini alır.
/// </summary>
public sealed class MessageWindow : NativeWindow, IDisposable
{
    public const uint TrayCallback = 0x8000 + 1; // WM_APP + 1
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

    public event Action<uint, uint, Point>? TrayMessage;
    public event Action? TaskbarCreated;

    public MessageWindow() => CreateHandle(new CreateParams { Caption = "BatteryTray" });

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == TrayCallback)
        {
            long l = m.LParam.ToInt64(), w = m.WParam.ToInt64();
            uint evt = (uint)(l & 0xFFFF), id = (uint)((l >> 16) & 0xFFFF);
            var anchor = new Point((short)(w & 0xFFFF), (short)((w >> 16) & 0xFFFF));
            TrayMessage?.Invoke(id, evt, anchor);
            return;
        }
        if (_taskbarCreated != 0 && m.Msg == (int)_taskbarCreated)
        {
            TaskbarCreated?.Invoke();
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
}
