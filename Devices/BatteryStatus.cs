namespace BatteryTray.Devices;

/// <summary>Bir cihazdan okunan pil bilgisi.</summary>
/// <param name="Percent">0-100</param>
/// <param name="Charging">Şarj oluyor mu?</param>
/// <param name="Full">Tamamen dolu mu? (cihaz söylüyorsa)</param>
/// <param name="Model">Cihazın kendi söylediği model adı (biliniyorsa).</param>
public sealed record BatteryStatus(int Percent, bool Charging, bool Full, string? Model = null);

/// <summary>Pil bilgisi okunabilen bir cihaz.</summary>
public interface IBatteryDevice
{
    /// <summary>Pil bilgisini okur. Cihaz kapalı, uykuda veya bağlı değilse null döner (hata fırlatmaz).</summary>
    BatteryStatus? Read();
}
