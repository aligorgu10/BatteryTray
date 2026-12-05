namespace BatteryTray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Destek için: BatteryTray.exe --rapor <dosya>  → cihaz raporunu yazar ve kapanır (simge açmaz)
        if (args.Length >= 2 && args[0] == "--rapor")
        {
            var trackers = new (string, BatteryTray.Devices.IBatteryDevice)[]
            {
                ("Mouse", TrayApp.CreateMouse()),
                ("Kulaklık", TrayApp.CreateHeadset()),
            };
            File.WriteAllText(args[1], Diagnostics.Build(trackers), new System.Text.UTF8Encoding(true));
            return;
        }

        // Tek kopya: program zaten çalışıyorsa ikinci kez açılmaz
        using var mutex = new Mutex(true, @"Local\BatteryTray_TekKopya", out bool first);
        if (!first) return;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
