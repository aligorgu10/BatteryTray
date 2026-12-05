using System.Text.Json;
using Microsoft.Win32;

namespace BatteryTray;

/// <summary>Bütün ayarlar. %AppData%\BatteryTray\settings.json dosyasına kaydedilir.</summary>
public sealed class AppSettings
{
    /// <summary>İlk uyarı (%). Pil bunun altına inince bir kez uyarılır.</summary>
    public int WarnLevel { get; set; } = 20;

    /// <summary>Son uyarı (%). Bunun altında simge kırmızı olur ve bir kez daha uyarılır.</summary>
    public int CriticalLevel { get; set; } = 10;

    /// <summary>Uyarı sesi: C:\Windows\Media içindeki dosya adı. Boş = sessiz.</summary>
    public string Sound { get; set; } = "Windows Battery Low.wav";

    /// <summary>%100 olunca "tamamen şarj oldu" bildirimi.</summary>
    public bool NotifyFull { get; set; } = true;

    /// <summary>Görev çubuğunda, ^ okunun solunda "🎧 30%  🖱 93%" göstergesi.</summary>
    public bool ShowOnTaskbar { get; set; } = true;

    public bool ShowMouse { get; set; } = true;
    public bool ShowHeadset { get; set; } = true;

    /// <summary>Kontrol sıklığı (saniye).</summary>
    public int IntervalSeconds { get; set; } = 60;

    // ----- Dosya -----
    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BatteryTray");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new()).Validated();
        }
        catch { /* bozuk dosya: varsayılanlarla devam */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { /* kaydedilemedi: program çalışmaya devam eder */ }
    }

    private AppSettings Validated()
    {
        WarnLevel = Math.Clamp(WarnLevel, 5, 50);
        CriticalLevel = Math.Clamp(CriticalLevel, 1, WarnLevel - 1);
        IntervalSeconds = Math.Clamp(IntervalSeconds, 15, 900);
        if (!ShowMouse && !ShowHeadset) ShowMouse = ShowHeadset = true;
        return this;
    }
}

/// <summary>Windows açılınca otomatik başlama (HKCU\...\Run).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "BatteryTray";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string v && v.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
