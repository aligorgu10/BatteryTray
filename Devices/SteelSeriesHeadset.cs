using BatteryTray.Hid;

namespace BatteryTray.Devices;

/// <summary>
/// SteelSeries Arctis Nova 7 ailesi kulaklık (Arctis Nova 7P dahil), USB kablosuz alıcısı üzerinden.
/// Alıcıya "durum" sorusu (0xB0) gönderilir; cevapta pil yüzdesi ve bağlantı/şarj durumu gelir.
/// Sadece sorgu; kulaklığın hiçbir ayarı değiştirilmez.
/// </summary>
public sealed class SteelSeriesHeadset : IBatteryDevice
{
    private const ushort SteelSeries = 0x1038;
    private const byte StatusRequest = 0xB0;

    // Cevaptaki durum baytı
    private const byte Offline = 0x00, Charging = 0x01;

    public BatteryStatus? Read()
    {
        var info = HidDevice.Enumerate(SteelSeries)
            .FirstOrDefault(i => i.UsagePage == 0xFFC0 && i.Usage == 0x0001 && i.OutputLength > 1);
        if (info == null) return null; // alıcı takılı değil

        try
        {
            using var dev = HidDevice.Open(info);
            if (dev == null) return null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                dev.Write(new byte[] { 0x00, StatusRequest });
                // Cevap: [0]=rapor no, [1]=0xB0, [2]=?, [3]=pil %, [4]=durum (0 kapalı, 1 şarj oluyor, 3 açık)
                var r = dev.ReadUntil(x => x.Length >= 5 && x[1] == StatusRequest, 1000);
                if (r == null) continue;
                if (r[4] == Offline) return null; // kulaklık kapalı
                int percent = Math.Clamp((int)r[3], 0, 100);
                bool charging = r[4] == Charging;
                return new BatteryStatus(percent, charging, charging && percent >= 100);
            }
            return null;
        }
        catch
        {
            return null;
        }
    }
}
