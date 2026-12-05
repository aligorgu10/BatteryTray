using System.Text;
using BatteryTray.Devices;
using BatteryTray.Hid;

namespace BatteryTray;

/// <summary>
/// "Cihaz raporu": desteklenmeyen bir mouse/kulaklık için geliştiriciye gönderilecek kısa metin dosyası.
/// Bağlı USB/HID cihazlarını (marka no, ürün no, ad, kanal bilgisi) ve hangi sürücünün ne okuduğunu listeler.
/// Seri numarası, kullanıcı adı ya da dosya yolu YAZILMAZ. Bilinmeyen cihazlara hiçbir mesaj gönderilmez.
/// </summary>
public static class Diagnostics
{
    public static string Build(IEnumerable<(string Name, IBatteryDevice Device)> trackers)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Battery Tray — cihaz raporu");
        sb.AppendLine($"Tarih: {DateTime.Now:yyyy-MM-dd HH:mm}   Sürüm: {Application.ProductVersion}   Windows: {Environment.OSVersion.Version}");
        sb.AppendLine();

        sb.AppendLine("== Okuma sonuçları ==");
        foreach (var (name, device) in trackers)
        {
            if (device is DeviceChain chain)
                foreach (var d in chain.Drivers) sb.AppendLine($"{name,-9} {Describe(d),-26} {Try(d)}");
            else sb.AppendLine($"{name,-9} {Describe(device),-26} {Try(device)}");
        }
        sb.AppendLine();

        sb.AppendLine("== Windows'un bildiği piller (Bluetooth) ==");
        try
        {
            var bt = BluetoothBattery.Scan();
            if (bt.Count == 0) sb.AppendLine("(yok)");
            foreach (var e in bt) sb.AppendLine($"{e.Name}: %{e.Percent}  tür: {e.Kind?.ToString() ?? "bilinmiyor"}");
        }
        catch (Exception ex) { sb.AppendLine("okunamadı: " + ex.Message); }
        sb.AppendLine();

        sb.AppendLine("== Bağlı HID cihazları ==");
        sb.AppendLine("VID:PID    UsagePage:Usage  giriş/çıkış/özellik  üretici — ürün");
        try
        {
            foreach (var i in HidDevice.Enumerate().OrderBy(i => i.VendorId).ThenBy(i => i.ProductId).ThenBy(i => i.UsagePage))
            {
                var man = HidDevice.GetManufacturer(i.Path) ?? "?";
                var prod = HidDevice.GetProduct(i.Path) ?? "?";
                sb.AppendLine($"{i.VendorId:X4}:{i.ProductId:X4}  {i.UsagePage:X4}:{i.Usage:X4}       " +
                              $"{i.InputLength,3}/{i.OutputLength,3}/{i.FeatureLength,3}        {man} — {prod}");
            }
        }
        catch (Exception ex) { sb.AppendLine("listelenemedi: " + ex.Message); }
        return sb.ToString();
    }

    private static string Describe(IBatteryDevice d) => d switch
    {
        LogitechMouse => "Logitech (HID++)",
        AtkMouse => "ATK / VXE / VGN",
        SteelSeriesHeadset => "SteelSeries Arctis",
        BluetoothBattery.Reader => "Bluetooth (Windows)",
        _ => d.GetType().Name
    };

    private static string Try(IBatteryDevice d)
    {
        try
        {
            var s = d.Read();
            return s == null ? "bulunamadı" : $"%{s.Percent}{(s.Charging ? " şarjda" : "")}  {s.Model}";
        }
        catch (Exception ex) { return "hata: " + ex.Message; }
    }

    /// <summary>Raporu masaüstüne kaydeder ve Not Defteri'nde açar.</summary>
    public static void SaveAndOpen(IEnumerable<(string, IBatteryDevice)> trackers)
    {
        var text = Build(trackers);
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "BatteryTray-cihaz-raporu.txt");
        File.WriteAllText(path, text, new UTF8Encoding(true));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }
}
