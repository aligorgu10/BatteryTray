using System.Runtime.InteropServices;
using BatteryTray.Tray;

namespace BatteryTray.Devices;

/// <summary>
/// Bluetooth ile bağlı cihazların pilini Windows'un kendisinden okur (Ayarlar → Bluetooth'ta görünen yüzde).
/// Markadan bağımsızdır: Havit, JBL, Sony vb. Bluetooth kulaklıklar ve Bluetooth mouse'lar.
/// Cihaza hiçbir mesaj gönderilmez, sadece Windows'un tuttuğu bilgi okunur.
/// Cihazın mouse mu kulaklık mı olduğu, aynı fiziksel cihaza ait (aynı "container") diğer Windows aygıtlarının
/// sınıfından anlaşılır: "Mouse" → mouse, "AudioEndpoint"/"MEDIA" → kulaklık.
/// </summary>
public static class BluetoothBattery
{
    public sealed record Entry(string Name, int Percent, DeviceKind? Kind);

    /// <summary>Pil bilgisi olan bütün cihazlar (her fiziksel cihaz bir kez).</summary>
    public static List<Entry> Scan()
    {
        var nodes = new List<(Guid Container, string Class, string? Name, int? Battery)>();
        var set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
        if (set == new IntPtr(-1)) return new();
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                var container = GetGuid(set, ref data, ContainerId);
                if (container == null || container == Guid.Empty) continue;
                var cls = GetString(set, ref data, DeviceClass) ?? "";
                var battery = GetByte(set, ref data, BatteryLevel);
                string? name = null;
                if (battery != null || cls.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase))
                    name = GetString(set, ref data, FriendlyName) ?? GetString(set, ref data, DeviceDesc);
                nodes.Add((container.Value, cls, name, battery));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }

        var result = new List<Entry>();
        foreach (var g in nodes.GroupBy(n => n.Container))
        {
            var withBattery = g.FirstOrDefault(n => n.Battery is >= 0 and <= 100);
            if (withBattery.Battery == null) continue;
            var classes = g.Select(n => n.Class).ToHashSet(StringComparer.OrdinalIgnoreCase);
            DeviceKind? kind = classes.Contains("Mouse") ? DeviceKind.Mouse
                             : classes.Contains("Keyboard") ? null
                             : classes.Contains("AudioEndpoint") || classes.Contains("MEDIA") ? DeviceKind.Headset
                             : null;
            // Ad: cihazın ana Bluetooth kaydının adı ("Havit H2002d"), yoksa pil kaydının adı
            var name = g.FirstOrDefault(n => n.Class.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase) && n.Name != null).Name
                       ?? withBattery.Name ?? "Bluetooth cihaz";
            result.Add(new Entry(name, withBattery.Battery!.Value, kind));
        }
        return result;
    }

    /// <summary>Belirli türdeki (mouse/kulaklık) ilk Bluetooth cihazın pilini okuyan sürücü.</summary>
    public sealed class Reader(DeviceKind kind) : IBatteryDevice
    {
        public BatteryStatus? Read()
        {
            var e = Scan().FirstOrDefault(x => x.Kind == kind);
            // Windows Bluetooth'ta şarj durumunu bildirmiyor: sadece yüzde
            return e == null ? null : new BatteryStatus(e.Percent, false, false, e.Name);
        }
    }

    // ----- Windows aygıt özellikleri -----
    private static readonly DEVPROPKEY BatteryLevel = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static readonly DEVPROPKEY DeviceDesc = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
    private static readonly DEVPROPKEY DeviceClass = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 9);
    private static readonly DEVPROPKEY FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly DEVPROPKEY ContainerId = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

    private const uint DIGCF_PRESENT = 0x2, DIGCF_ALLCLASSES = 0x4;
    private const uint DEVPROP_TYPE_BYTE = 0x3, DEVPROP_TYPE_GUID = 0xD, DEVPROP_TYPE_STRING = 0x12;

    private static byte[]? Get(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key, uint wantType)
    {
        var k = key;
        var buf = new byte[512];
        if (!SetupDiGetDevicePropertyW(set, ref d, ref k, out uint type, buf, buf.Length, out int size, 0)) return null;
        return type == wantType ? buf[..size] : null;
    }

    private static int? GetByte(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key) =>
        Get(set, ref d, key, DEVPROP_TYPE_BYTE) is { Length: >= 1 } b ? b[0] : null;

    private static Guid? GetGuid(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key) =>
        Get(set, ref d, key, DEVPROP_TYPE_GUID) is { Length: 16 } b ? new Guid(b) : null;

    private static string? GetString(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key) =>
        Get(set, ref d, key, DEVPROP_TYPE_STRING) is { } b ? System.Text.Encoding.Unicode.GetString(b).TrimEnd('\0') : null;

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DEVPROPKEY(Guid fmtid, uint pid) { public readonly Guid Fmtid = fmtid; public readonly uint Pid = pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public int DevInst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr guid, string? enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key,
        out uint type, byte[] buffer, int size, out int required, uint flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
}
