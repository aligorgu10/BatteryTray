using BatteryTray.Hid;

namespace BatteryTray.Devices;

/// <summary>
/// ATK / VXE / VGN kablosuz mouse (2.4G alıcı veya kablo). İki alıcı ailesi var:
///  • Eski (Compx) alıcılar: üretici kanalı UsagePage FF02 / Usage 0002.
///    Soru: 17 bayt [08, 04, 0…0, 49] → cevap [0]=08, [1]=04, [6]=pil %, [7]=kablolu mu.
///  • Yeni (Nordic, ör. A9 8K) alıcılar: UsagePage FF05 / Usage 0001.
///    Soru: [08, 7D, 72, 02, 00, bağlantı(1=alıcı, 0=kablo), 07, 01] → cevap [1]=72, [5]=07,
///    [2]=0 ise mouse cevap verdi (değilse uykuda), [7]=pil %.
/// Bayt düzenleri topluluk çalışmalarından (MIT lisanslı Ixpolyo/wireless-battery-overlay ve Lkig/ATK-A9-Battery)
/// öğrenildi; kod sıfırdan yazıldı. Sadece pil SORGUSU gönderilir, mouse'un ayarları değiştirilmez.
/// Not: ATK'nın web sürücüsü (hub.atk.pro) açıkken kanalı tek başına tutabilir; o zaman okunamaz.
/// </summary>
public sealed class AtkMouse : IBatteryDevice
{
    /// <summary>ATK/VXE/VGN alıcılarında görülen üretici numaraları.</summary>
    private static readonly ushort[] Vendors = { 0x3554, 0x373B };

    private string? _cachedPath;

    public BatteryStatus? Read()
    {
        var all = Vendors.SelectMany(v => HidDevice.Enumerate(v)).ToList();
        var candidates = all.Where(i => (i.UsagePage == 0xFF02 && i.Usage == 0x0002) ||
                                        (i.UsagePage == 0xFF05 && i.Usage == 0x0001))
                            .OrderByDescending(i => i.Path == _cachedPath) // en son çalışan önce
                            .ToList();
        foreach (var info in candidates)
        {
            var s = info.UsagePage == 0xFF02 ? ReadCompx(info) : ReadNordic(info);
            if (s != null)
            {
                _cachedPath = info.Path;
                return s;
            }
        }
        return null; // alıcı yok, mouse kapalı/uykuda veya ATK sürücüsü kanalı tutuyor
    }

    private static BatteryStatus? ReadCompx(HidInfo info)
    {
        try
        {
            using var dev = HidDevice.Open(info);
            if (dev == null) return null;
            var req = new byte[17];
            req[0] = 0x08; req[1] = 0x04; req[16] = 0x49;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                dev.Write(req);
                var r = dev.ReadUntil(x => x.Length >= 8 && x[0] == 0x08 && x[1] == 0x04, 600);
                if (r == null) continue;
                int pct = r[6];
                if (pct > 100) return null;
                bool wired = r[7] != 0;
                return new BatteryStatus(pct, wired, wired && pct >= 100, Model(info, "ATK mouse"));
            }
        }
        catch { }
        return null;
    }

    private static BatteryStatus? ReadNordic(HidInfo info)
    {
        try
        {
            using var dev = HidDevice.Open(info);
            if (dev == null) return null;
            // Önce kablolu (0), sonra alıcı üzerinden (1) dene
            foreach (byte link in new byte[] { 0, 1 })
            {
                dev.Write(new byte[] { 0x08, 0x7D, 0x72, 0x02, 0x00, link, 0x07, 0x01 });
                var r = dev.ReadUntil(x => x.Length >= 10 && x[1] == 0x72 && x[5] == 0x07, 700);
                if (r == null || r[2] != 0) continue; // cevap yok ya da mouse uyuyor
                int pct = r[7];
                int mv = r[8] | (r[9] << 8);
                if (pct > 100 || (pct == 0 && mv < 2000)) continue; // boş/yer tutucu cevap
                bool wired = link == 0;
                return new BatteryStatus(pct, wired, wired && pct >= 100, Model(info, "ATK mouse"));
            }
        }
        catch { }
        return null;
    }

    private static string Model(HidInfo info, string fallback) =>
        HidDevice.GetProduct(info.Path) is { Length: > 0 } p ? p : fallback;
}
