namespace BatteryTray.Devices;

/// <summary>
/// Bir cihaz türü (mouse ya da kulaklık) için birden çok marka sürücüsünü sırayla dener.
/// İlk cevap veren hatırlanır ve bir dahaki sefere önce o denenir, böylece her kontrol hızlı kalır.
/// Hiçbir sürücü hata fırlatsa bile program çökmez: o sürücü atlanır.
/// </summary>
public sealed class DeviceChain(params IBatteryDevice[] drivers) : IBatteryDevice
{
    private IBatteryDevice? _last;

    public IReadOnlyList<IBatteryDevice> Drivers => drivers;

    public BatteryStatus? Read()
    {
        var order = _last == null ? drivers : drivers.OrderByDescending(d => d == _last).ToArray();
        foreach (var d in order)
        {
            BatteryStatus? s;
            try { s = d.Read(); }
            catch { s = null; }
            if (s != null)
            {
                _last = d;
                return s;
            }
        }
        return null;
    }
}
