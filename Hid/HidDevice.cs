using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BatteryTray.Hid;

/// <summary>Bilgisayara bağlı bir HID arayüzünün bilgileri (açmadan önce).</summary>
public sealed record HidInfo(string Path, ushort VendorId, ushort ProductId, ushort UsagePage, ushort Usage,
    int InputLength, int OutputLength, int FeatureLength);

/// <summary>
/// Windows'un HID fonksiyonlarıyla USB cihazlarına (mouse alıcısı, kulaklık alıcısı) kısa mesaj gönderip cevap okur.
/// Sadece "pil seviyesi kaç?" gibi sorgu mesajları kullanılır; cihaz ayarları değiştirilmez.
/// </summary>
public sealed class HidDevice : IDisposable
{
    private readonly FileStream _stream;
    public HidInfo Info { get; }

    private HidDevice(HidInfo info, FileStream stream)
    {
        Info = info;
        _stream = stream;
    }

    /// <summary>Bilgisayardaki bütün HID arayüzlerini listeler. Açılamayanlar atlanır.</summary>
    public static List<HidInfo> Enumerate(ushort? vendorId = null)
    {
        var list = new List<HidInfo>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == new IntPtr(-1)) return list;
        try
        {
            var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref iface); i++)
            {
                var path = GetPath(set, ref iface);
                if (path == null) continue;
                if (vendorId is ushort vid && !path.Contains($"vid_{vid:x4}", StringComparison.OrdinalIgnoreCase)) continue;
                var info = Query(path);
                if (info != null) list.Add(info);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    /// <summary>Arayüzü okuma/yazma için açar. Açılamazsa null.</summary>
    public static HidDevice? Open(HidInfo info)
    {
        var h = CreateFile(info.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid) { h.Dispose(); return null; }
        return new HidDevice(info, new FileStream(h, FileAccess.ReadWrite, 0, isAsync: true));
    }

    /// <summary>Rapor gönderir. Veri, arayüzün rapor uzunluğuna sıfırla tamamlanır.</summary>
    public void Write(byte[] report)
    {
        var buf = new byte[Math.Max(Info.OutputLength, report.Length)];
        Array.Copy(report, buf, report.Length);
        using var cts = new CancellationTokenSource(1000);
        _stream.WriteAsync(buf, cts.Token).AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Bir rapor okur. Süre dolarsa null.</summary>
    public byte[]? Read(int timeoutMs)
    {
        var buf = new byte[Math.Max(Info.InputLength, 1)];
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            int n = _stream.ReadAsync(buf, cts.Token).AsTask().GetAwaiter().GetResult();
            return n > 0 ? buf[..n] : null;
        }
        catch (OperationCanceledException) { return null; }
        catch (IOException) { return null; } // cihaz çıkarıldı
    }

    /// <summary>Belirtilen süre içinde koşula uyan ilk cevabı bekler (başka programların mesajları atlanır).</summary>
    public byte[]? ReadUntil(Func<byte[], bool> match, int timeoutMs)
    {
        var end = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            long left = end - Environment.TickCount64;
            if (left <= 0) return null;
            var r = Read((int)left);
            if (r == null) return null;
            if (match(r)) return r;
        }
    }

    public void Dispose() => _stream.Dispose();

    /// <summary>Cihazın kendi söylediği ürün adı (ör. "ATK X1 Ultimate"). Okunamazsa null.</summary>
    public static string? GetProduct(string path) => GetString(path, true);

    /// <summary>Cihazın üretici adı. Okunamazsa null.</summary>
    public static string? GetManufacturer(string path) => GetString(path, false);

    private static string? GetString(string path, bool product)
    {
        try
        {
            using var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid) return null;
            var buf = new byte[256];
            bool ok = product ? HidD_GetProductString(h, buf, buf.Length) : HidD_GetManufacturerString(h, buf, buf.Length);
            if (!ok) return null;
            var s = System.Text.Encoding.Unicode.GetString(buf).Split('\0')[0].Trim();
            return s.Length > 0 ? s : null;
        }
        catch { return null; }
    }

    // ----- Yardımcılar -----
    private static HidInfo? Query(string path)
    {
        // Erişim istemeden açılır: sadece bilgi okumak için (başka program kullanıyor olsa bile çalışır)
        using var h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
        if (!HidD_GetAttributes(h, ref attr)) return null;
        if (!HidD_GetPreparsedData(h, out var pre)) return null;
        try
        {
            if (HidP_GetCaps(pre, out var caps) != HIDP_STATUS_SUCCESS) return null;
            return new HidInfo(path, attr.VendorID, attr.ProductID, caps.UsagePage, caps.Usage,
                caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength);
        }
        finally { HidD_FreePreparsedData(pre); }
    }

    private static string? GetPath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA iface)
    {
        SetupDiGetDeviceInterfaceDetail(set, ref iface, IntPtr.Zero, 0, out int size, IntPtr.Zero);
        if (size == 0) return null;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6); // cbSize
            if (!SetupDiGetDeviceInterfaceDetail(set, ref iface, buf, size, out _, IntPtr.Zero)) return null;
            return Marshal.PtrToStringUni(buf + 4);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // ----- Windows fonksiyonları -----
    private const uint DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HIDP_CAPS caps);
    [DllImport("hid.dll")] private static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll")] private static extern bool HidD_GetManufacturerString(SafeFileHandle h, byte[] buf, int len);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid guid, uint index,
        ref SP_DEVICE_INTERFACE_DATA data);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data,
        IntPtr detail, int size, out int required, IntPtr devInfo);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition,
        uint flags, IntPtr template);
}
