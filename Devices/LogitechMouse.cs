using BatteryTray.Hid;

namespace BatteryTray.Devices;

/// <summary>
/// Logitech G kablosuz mouse (ör. G PRO X SUPERLIGHT 2). LIGHTSPEED alıcısı veya kablo üzerinden,
/// Logitech'in HID++ 2.0 protokolüyle pil durumunu sorar (G HUB'ın kullandığı yöntemin aynısı).
/// Sadece sorgu mesajları gönderilir; mouse'un hiçbir ayarı değiştirilmez.
/// </summary>
public sealed class LogitechMouse : IBatteryDevice
{
    private const ushort Logitech = 0x046D;
    private const ushort FeatureDeviceName = 0x0005, FeatureUnifiedBattery = 0x1004, FeatureBatteryStatus = 0x1000;
    private const byte LongReport = 0x11;
    private const int TimeoutMs = 1500;

    /// <summary>En son mouse'un bulunduğu yer (her seferinde baştan aramamak için).</summary>
    private (string Path, byte Index)? _cached;
    private string? _model;
    private byte _sw;

    public BatteryStatus? Read()
    {
        var collections = HidDevice.Enumerate(Logitech)
            .Where(i => i.UsagePage == 0xFF00 && i.Usage == 0x0002) // HID++ uzun mesaj kanalı
            .ToList();
        if (collections.Count == 0) { _cached = null; return null; }

        // 1) Bilinen yerde dene
        if (_cached is { } c && collections.FirstOrDefault(i => i.Path == c.Path) is { } known)
        {
            var s = TryRead(known, c.Index, quick: false);
            if (s != null) return s;
        }

        // 2) Ara: alıcıya bağlı cihazlar 1-6, kabloyla bağlı mouse 0xFF
        foreach (var info in collections)
        {
            foreach (byte idx in new byte[] { 0xFF, 1, 2, 3, 4, 5, 6 })
            {
                if (_cached is { } cc && cc.Path == info.Path && cc.Index == idx) continue; // zaten denendi
                var s = TryRead(info, idx, quick: true);
                if (s != null)
                {
                    _cached = (info.Path, idx);
                    return s;
                }
            }
        }
        return null; // kapalı, uykuda veya bağlı değil
    }

    private BatteryStatus? TryRead(HidInfo info, byte idx, bool quick)
    {
        try
        {
            using var dev = HidDevice.Open(info);
            if (dev == null) return null;
            int timeout = quick ? 400 : TimeoutMs;
            int attempts = quick ? 1 : 2;

            // Bu bir mouse mu? (Aynı alıcıya klavye de bağlı olabilir.)
            byte nameIdx = GetFeatureIndex(dev, idx, FeatureDeviceName, timeout, attempts);
            if (nameIdx == 0) return null;
            var type = Ask(dev, idx, nameIdx, 2, timeout, attempts);
            if (type == null || type[4] != 3) return null; // 3 = mouse
            _model ??= ReadName(dev, idx, nameIdx, timeout);

            // Yeni mouse'lar: Unified Battery (yüzde + şarj durumu)
            byte fi = GetFeatureIndex(dev, idx, FeatureUnifiedBattery, timeout, attempts);
            if (fi != 0)
            {
                var r = Ask(dev, idx, fi, 1, timeout, attempts); // get_status
                if (r == null) return null;
                int percent = r[4];
                int charging = r[6]; // 0 boşalıyor, 1 şarj, 2 yavaş şarj, 3 dolu, 4 hata
                return new BatteryStatus(Math.Clamp(percent, 0, 100), charging is 1 or 2 or 3, charging == 3, _model);
            }

            // Eski mouse'lar: Battery Status (yüzde + durum)
            fi = GetFeatureIndex(dev, idx, FeatureBatteryStatus, timeout, attempts);
            if (fi != 0)
            {
                var r = Ask(dev, idx, fi, 0, timeout, attempts);
                if (r == null) return null;
                int status = r[6]; // 0 boşalıyor, 1-2 şarj, 3 dolu
                return new BatteryStatus(Math.Clamp((int)r[4], 0, 100), status is 1 or 2 or 3, status == 3, _model);
            }
            return null;
        }
        catch
        {
            return null; // alıcı çıkarıldı vb.
        }
    }

    private byte GetFeatureIndex(HidDevice dev, byte idx, ushort feature, int timeout, int attempts)
    {
        var r = Ask(dev, idx, 0x00, 0, timeout, attempts, (byte)(feature >> 8), (byte)feature);
        return r == null ? (byte)0 : r[4];
    }

    private string? ReadName(HidDevice dev, byte idx, byte nameIdx, int timeout)
    {
        var count = Ask(dev, idx, nameIdx, 0, timeout, 1);
        if (count == null || count[4] == 0) return null;
        var name = new System.Text.StringBuilder();
        for (int off = 0; off < count[4]; off += 16)
        {
            var part = Ask(dev, idx, nameIdx, 1, timeout, 1, (byte)off);
            if (part == null) return null;
            name.Append(System.Text.Encoding.ASCII.GetString(part, 4, Math.Min(16, count[4] - off)));
        }
        return name.ToString().Trim('\0', ' ');
    }

    /// <summary>
    /// HID++ sorusu gönderir ve SADECE bu soruya ait cevabı bekler.
    /// Her soruya ayrı bir etiket (1-15) verilir; G HUB gibi başka programların mesajları karışmaz.
    /// </summary>
    private byte[]? Ask(HidDevice dev, byte idx, byte feature, byte function, int timeout, int attempts, params byte[] args)
    {
        _sw = (byte)(_sw % 15 + 1);
        byte tag = (byte)((function << 4) | _sw);
        var msg = new byte[] { LongReport, idx, feature, tag }.Concat(args).ToArray();
        for (int i = 0; i < attempts; i++)
        {
            dev.Write(msg);
            var r = dev.ReadUntil(x => x.Length >= 7 && x[1] == idx &&
                ((x[2] == feature && x[3] == tag) ||             // cevap
                 (x[2] == 0xFF && x[3] == feature && x[4] == tag)), // hata cevabı
                timeout);
            if (r == null) continue;
            return r[2] == 0xFF ? null : r;
        }
        return null;
    }
}
