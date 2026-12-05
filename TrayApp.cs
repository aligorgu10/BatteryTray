using System.Media;
using BatteryTray.Devices;
using BatteryTray.Tray;
using Microsoft.Win32;

namespace BatteryTray;

/// <summary>
/// Programın kendisi: pencere yok, sadece iki tepsi simgesi.
/// Belirli aralıklarla cihazlara pil durumunu sorar, simgeleri günceller, gerekirse uyarır.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly MessageWindow _window = new();
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly TaskbarWidget _widget = new();
    private readonly Tracked _mouse;
    private readonly Tracked _headset;
    private readonly SynchronizationContext _ui;
    private int _polling; // aynı anda iki kontrol çalışmasın

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _mouse = new Tracked("Mouse", DeviceKind.Mouse,
            CreateMouse(),

            new TrayIcon(_window, 1));
        _headset = new Tracked("Kulaklık", DeviceKind.Headset,
            CreateHeadset(),

            new TrayIcon(_window, 2));

        foreach (var t in Devices)
        {
            t.Icon.MenuRequested += ShowMenu;
            Redraw(t); // önce "bağlı değil" görünümüyle göster, ilk okuma birazdan gelir
        }
        ApplyVisibility();

        // Görev çubuğundaki "🎧 30%  🖱 93%" göstergesi
        _widget.MenuRequested += () => ShowMenu(Cursor.Position);
        _window.TaskbarCreated += () => _widget.Reattach(); // Explorer yeniden başladı
        ApplyWidget();

        _timer.Interval = _settings.IntervalSeconds * 1000;
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
        Poll();

        // Görev çubuğu açık/koyu tema veya ekran ölçeği değişirse simgeleri yeniden çiz
        SystemEvents.UserPreferenceChanged += OnSystemChanged;
        SystemEvents.DisplaySettingsChanged += OnSystemChanged;
    }

    /// <summary>Mouse sürücüleri, denenme sırasıyla.</summary>
    public static DeviceChain CreateMouse() =>
        new(new LogitechMouse(), new AtkMouse(), new BluetoothBattery.Reader(DeviceKind.Mouse));

    /// <summary>Kulaklık sürücüleri, denenme sırasıyla.</summary>
    public static DeviceChain CreateHeadset() =>
        new(new SteelSeriesHeadset(), new BluetoothBattery.Reader(DeviceKind.Headset));

    private IEnumerable<Tracked> Devices => new[] { _mouse, _headset };

    private bool IsShown(Tracked t) => t == _mouse ? _settings.ShowMouse : _settings.ShowHeadset;

    // ===================== Kontrol =====================

    /// <summary>Pil durumlarını arka planda okur (arayüz donmasın), sonra simgeleri günceller.</summary>
    private void Poll()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        var targets = Devices.Where(IsShown).ToList();
        Task.Run(() =>
        {
            var results = targets.Select(t => (t, SafeRead(t.Device))).ToList();
            _ui.Post(_ =>
            {
                foreach (var (t, status) in results) OnRead(t, status);
                Interlocked.Exchange(ref _polling, 0);
            }, null);
        });
    }

    private static BatteryStatus? SafeRead(IBatteryDevice d)
    {
        try { return d.Read(); }
        catch { return null; }
    }

    private void OnRead(Tracked t, BatteryStatus? s)
    {
        t.Status = s;
        t.Checked = true;
        if (s != null) t.LastKnown = s;
        if (s?.Model is { Length: > 0 } m) t.Model = m;
        Redraw(t);
        CheckAlerts(t, s);
    }

    // ===================== Uyarılar =====================

    private void CheckAlerts(Tracked t, BatteryStatus? s)
    {
        if (s == null || !IsShown(t)) return; // bağlı değilken uyarı yok

        if (s.Charging)
        {
            // Şarja takıldı: düşük pil uyarıları sıfırlanır, şarj olurken uyarı verilmez
            t.WarnedLow = t.WarnedCritical = false;
            if (_settings.NotifyFull && !t.NotifiedFull && (s.Full || s.Percent >= 100))
            {
                t.NotifiedFull = true;
                Alert(t, $"{t.Name} tamamen şarj oldu", $"{t.Name} %100 dolu. Şarjdan çıkarabilirsin.", warning: false);
            }
            return;
        }

        if (s.Percent < 95) t.NotifiedFull = false;
        // Şarjı biz görmeden yükseldiyse (ör. iki kontrol arasında şarj edildi) uyarıları sıfırla
        if (s.Percent >= _settings.WarnLevel + 5) t.WarnedLow = t.WarnedCritical = false;

        if (s.Percent < _settings.CriticalLevel && !t.WarnedCritical)
        {
            t.WarnedCritical = t.WarnedLow = true;
            Alert(t, $"{t.Name} pili bitmek üzere", $"%{s.Percent} kaldı. Hemen şarja tak.", warning: true);
        }
        else if (s.Percent < _settings.WarnLevel && !t.WarnedLow)
        {
            t.WarnedLow = true;
            Alert(t, $"{t.Name} pili azaldı", $"%{s.Percent} kaldı. Şarj etmeyi unutma.", warning: true);
        }
    }

    private void Alert(Tracked t, string title, string text, bool warning)
    {
        PlaySound(_settings.Sound);
        t.Icon.Notify(title, text, warning);
    }

    private static void PlaySound(string file)
    {
        if (string.IsNullOrEmpty(file)) return;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", file);
        if (!File.Exists(path)) return;
        try
        {
            using var player = new SoundPlayer(path);
            player.Play(); // arka planda çalar, programı bekletmez
        }
        catch { /* ses çalınamadı: sorun değil */ }
    }

    // ===================== Simgeler =====================

    private IconState StateOf(Tracked t)
    {
        var s = t.Status;
        return s == null ? IconState.Offline
             : s.Charging ? IconState.Charging
             : s.Percent < _settings.CriticalLevel ? IconState.Low
             : IconState.Normal;
    }

    private void Redraw(Tracked t)
    {
        var icon = IconRenderer.Render(t.Kind, StateOf(t), t.Status?.Percent ?? 0, SystemInformation.SmallIconSize.Width);
        t.Icon.Update(icon, Tooltip(t));
        RedrawWidget();
    }

    /// <summary>Görev çubuğundaki göstergeyi günceller (sıra: kulaklık, mouse).</summary>
    private void RedrawWidget()
    {
        if (_widget == null) return;
        var shown = new[] { _headset, _mouse }.Where(IsShown).ToList();
        var items = shown.Select(t => new WidgetItem(t.Kind, StateOf(t), t.Status?.Percent)).ToList();
        var tip = string.Join("\n", shown.Select(t => Tooltip(t) + (t.Model != null ? $"  ({t.Model})" : "")));
        _widget.Update(items, tip);
    }

    private void ApplyWidget()
    {
        if (_settings.ShowOnTaskbar)
        {
            if (!_widget.Attach()) return;
            RedrawWidget();
        }
        else _widget.Detach();
    }

    /// <summary>Üzerine gelince çıkan yazı, ör. "Mouse: %64 – Şarj oluyor".</summary>
    private static string Tooltip(Tracked t)
    {
        var s = t.Status;
        if (!t.Checked) return $"{t.Name}: kontrol ediliyor…";
        if (s == null)
            return t.LastKnown is { } last
                ? $"{t.Name}: bağlı değil (son: %{last.Percent})"
                : $"{t.Name}: bağlı değil";
        var state = s.Full ? " – Tamamen dolu" : s.Charging ? " – Şarj oluyor" : "";
        return $"{t.Name}: %{s.Percent}{state}";
    }

    private void ApplyVisibility()
    {
        foreach (var t in Devices)
        {
            if (IsShown(t)) t.Icon.Show();
            else t.Icon.Hide();
        }
    }

    private void OnSystemChanged(object? sender, EventArgs e) =>
        _ui.Post(_ => { foreach (var t in Devices) Redraw(t); _widget.Refresh(); }, null);

    // ===================== Sağ tık menüsü =====================

    private ContextMenuStrip? _menu;

    private void ShowMenu(Point anchor)
    {
        _menu?.Dispose();
        _menu = BuildMenu();
        SetForegroundWindow(_window.Handle); // menü, dışarı tıklayınca kapansın diye
        _menu.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
    }

    private ContextMenuStrip BuildMenu()
    {
        var m = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new DarkColors()), ShowImageMargin = false, ShowCheckMargin = true };
        m.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xF0);

        // Durum satırları
        foreach (var t in Devices.Where(IsShown))
        {
            var model = t.Model != null ? $" ({t.Model})" : "";
            m.Items.Add(new ToolStripMenuItem(Tooltip(t) + model) { Enabled = false });
        }
        m.Items.Add("Şimdi yenile", null, (_, _) => Poll());
        m.Items.Add(new ToolStripSeparator());

        // Uyarı seviyeleri
        var levels = new ToolStripMenuItem("Uyarı seviyeleri");
        var warn = new ToolStripMenuItem("İlk uyarı");
        foreach (var v in new[] { 30, 25, 20, 15 })
            warn.DropDownItems.Add(Check($"%{v}", _settings.WarnLevel == v, v > _settings.CriticalLevel, () =>
            {
                _settings.WarnLevel = v;
                ResetAlerts();
            }));
        var crit = new ToolStripMenuItem("Son uyarı (kırmızı)");
        foreach (var v in new[] { 15, 10, 5 })
            crit.DropDownItems.Add(Check($"%{v}", _settings.CriticalLevel == v, v < _settings.WarnLevel, () =>
            {
                _settings.CriticalLevel = v;
                ResetAlerts();
            }));
        levels.DropDownItems.AddRange(new ToolStripItem[] { warn, crit });
        m.Items.Add(levels);

        // Uyarı sesi
        var sound = new ToolStripMenuItem("Uyarı sesi");
        foreach (var (name, file) in Sounds)
            sound.DropDownItems.Add(Check(name, _settings.Sound == file, true, () =>
            {
                _settings.Sound = file;
                PlaySound(file); // seçince bir kez dinlet
            }));
        m.Items.Add(sound);

        m.Items.Add(Check("Görev çubuğunda yazıyla göster", _settings.ShowOnTaskbar, true, () =>
        {
            _settings.ShowOnTaskbar = !_settings.ShowOnTaskbar;
            ApplyWidget();
        }));

        m.Items.Add(Check("Tam şarj bildirimi", _settings.NotifyFull, true, () => _settings.NotifyFull = !_settings.NotifyFull));

        // Gösterilecek cihazlar (en az biri açık kalmalı, yoksa menüye ulaşılamaz)
        var devices = new ToolStripMenuItem("Gösterilecek cihazlar");
        devices.DropDownItems.Add(Check("Mouse", _settings.ShowMouse, _settings.ShowHeadset || !_settings.ShowMouse, () =>
        {
            _settings.ShowMouse = !_settings.ShowMouse;
            ApplyVisibility();
            Poll();
        }));
        devices.DropDownItems.Add(Check("Kulaklık", _settings.ShowHeadset, _settings.ShowMouse || !_settings.ShowHeadset, () =>
        {
            _settings.ShowHeadset = !_settings.ShowHeadset;
            ApplyVisibility();
            Poll();
        }));
        m.Items.Add(devices);

        // Kontrol sıklığı
        var interval = new ToolStripMenuItem("Kontrol sıklığı");
        foreach (var (name, sec) in new[] { ("30 saniye", 30), ("1 dakika", 60), ("2 dakika", 120), ("5 dakika", 300) })
            interval.DropDownItems.Add(Check(name, _settings.IntervalSeconds == sec, true, () =>
            {
                _settings.IntervalSeconds = sec;
                _timer.Interval = sec * 1000;
            }));
        m.Items.Add(interval);

        m.Items.Add(Check("Windows açılınca başlat", Autostart.IsEnabled, true, () =>
        {
            try { Autostart.Set(!Autostart.IsEnabled); }
            catch (Exception ex) { MessageBox.Show("Ayarlanamadı: " + ex.Message, "Battery Tray"); }
        }));

        m.Items.Add(new ToolStripSeparator());
        var help = new ToolStripMenuItem("Cihazım görünmüyor");
        help.DropDownItems.Add(new ToolStripMenuItem(
            "Desteklenen: Logitech G, ATK / VXE / VGN mouse, SteelSeries Arctis Nova 7,\nBluetooth mouse ve kulaklıklar (Havit dahil)") { Enabled = false });
        help.DropDownItems.Add("Cihaz raporu oluştur (masaüstüne kaydeder)", null, (_, _) => CreateReport());
        m.Items.Add(help);
        m.Items.Add("Çıkış", null, (_, _) => ExitThread());
        ApplyDark(m.Items, m.Renderer, m.ForeColor);
        return m;
    }

    /// <summary>Alt menülere de aynı koyu görünümü uygular.</summary>
    private static void ApplyDark(ToolStripItemCollection items, ToolStripRenderer renderer, Color fore)
    {
        foreach (ToolStripItem item in items)
        {
            item.ForeColor = fore;
            if (item is ToolStripMenuItem { HasDropDownItems: true } sub)
            {
                sub.DropDown.Renderer = renderer;
                if (sub.DropDown is ToolStripDropDownMenu dd) { dd.ShowImageMargin = false; dd.ShowCheckMargin = true; }
                ApplyDark(sub.DropDownItems, renderer, fore);
            }
        }
    }

    /// <summary>İşaretli menü maddesi. Tıklanınca ayarı değiştirir ve dosyaya kaydeder.</summary>
    private ToolStripMenuItem Check(string text, bool isChecked, bool enabled, Action onClick)
    {
        var item = new ToolStripMenuItem(text) { Checked = isChecked, Enabled = enabled };
        item.Click += (_, _) =>
        {
            onClick();
            _settings.Save();
            foreach (var t in Devices) Redraw(t); // ör. kırmızı sınırı değiştiyse
        };
        return item;
    }

    /// <summary>Raporu arka planda hazırlar (cihazlar sorgulanırken menü donmasın).</summary>
    private void CreateReport()
    {
        var list = Devices.Select(t => (t.Name, t.Device)).ToList();
        Task.Run(() =>
        {
            try { Diagnostics.SaveAndOpen(list); }
            catch (Exception ex) { _ui.Post(_ => MessageBox.Show("Rapor oluşturulamadı: " + ex.Message, "Battery Tray"), null); }
        });
    }

    private void ResetAlerts()
    {
        foreach (var t in Devices) t.WarnedLow = t.WarnedCritical = false;
    }

    /// <summary>Seçilebilen sesler (C:\Windows\Media).</summary>
    private static readonly (string Name, string File)[] Sounds =
    {
        ("Sessiz", ""),
        ("Pil zayıf (Windows)", "Windows Battery Low.wav"),
        ("Pil kritik (Windows)", "Windows Battery Critical.wav"),
        ("Bildirim", "Windows Notify System Generic.wav"),
        ("Ding", "Windows Ding.wav"),
        ("Çan", "chimes.wav"),
        ("Alarm", "Alarm01.wav"),
    };

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        SystemEvents.UserPreferenceChanged -= OnSystemChanged;
        SystemEvents.DisplaySettingsChanged -= OnSystemChanged;
        foreach (var t in Devices) t.Icon.Dispose();
        _widget.Dispose();
        _menu?.Dispose();
        _window.Dispose();
        base.ExitThreadCore();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    /// <summary>Takip edilen bir cihaz ve onun uyarı durumu.</summary>
    private sealed class Tracked(string name, DeviceKind kind, IBatteryDevice device, TrayIcon icon)
    {
        public string Name { get; } = name;
        public DeviceKind Kind { get; } = kind;
        public IBatteryDevice Device { get; } = device;
        public TrayIcon Icon { get; } = icon;
        public BatteryStatus? Status { get; set; }
        /// <summary>En az bir kez okundu mu? (Okunmadan "bağlı değil" demeyelim.)</summary>
        public bool Checked { get; set; }
        public BatteryStatus? LastKnown { get; set; }
        public string? Model { get; set; }
        public bool WarnedLow { get; set; }
        public bool WarnedCritical { get; set; }
        public bool NotifiedFull { get; set; }
    }
}

/// <summary>Sağ tık menüsünün koyu renkleri.</summary>
internal sealed class DarkColors : ProfessionalColorTable
{
    private static readonly Color Back = Color.FromArgb(0x1B, 0x20, 0x29);
    private static readonly Color Border = Color.FromArgb(0x2E, 0x35, 0x42);
    private static readonly Color Hover = Color.FromArgb(0x2A, 0x31, 0x3D);

    public override Color ToolStripDropDownBackground => Back;
    public override Color ImageMarginGradientBegin => Back;
    public override Color ImageMarginGradientMiddle => Back;
    public override Color ImageMarginGradientEnd => Back;
    public override Color MenuBorder => Border;
    public override Color MenuItemBorder => Hover;
    public override Color MenuItemSelected => Hover;
    public override Color MenuItemSelectedGradientBegin => Hover;
    public override Color MenuItemSelectedGradientEnd => Hover;
    public override Color MenuItemPressedGradientBegin => Hover;
    public override Color MenuItemPressedGradientEnd => Hover;
    public override Color SeparatorDark => Border;
    public override Color SeparatorLight => Back;
    public override Color CheckBackground => Color.FromArgb(0x8B, 0x5C, 0xF6);
    public override Color CheckSelectedBackground => Color.FromArgb(0x9D, 0x74, 0xF8);
    public override Color CheckPressedBackground => Color.FromArgb(0x9D, 0x74, 0xF8);
}
