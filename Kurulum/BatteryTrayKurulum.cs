// Battery Tray kurulum programı. Her Windows 10/11'de bulunan .NET Framework 4.x ile çalışır (ek bir şey kurmak gerekmez).
// Yönetici izni İSTEMEZ: sadece kullanıcının kendi klasörüne (%LOCALAPPDATA%\Programs\BatteryTray) kurar,
// kayıt defterinde sadece HKEY_CURRENT_USER kullanır.
//   BatteryTrayKurulum.exe   → kurulum penceresi (içinde BatteryTray.exe ve Kaldir.exe gömülü)
//   Kaldir.exe               → kaldırma
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BatteryTraySetup
{
    internal static class Program
    {
        internal const string AppName = "Battery Tray";
        internal const string ExeName = "BatteryTray.exe";
        internal const string Version = "1.1.0";
        internal const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BatteryTray";
        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string RunName = "BatteryTray";

        internal static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "BatteryTray"); }
        }
        internal static string ExePath { get { return Path.Combine(InstallDir, ExeName); } }
        internal static string UninstallerPath { get { return Path.Combine(InstallDir, "Kaldir.exe"); } }
        internal static string StartMenuLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Battery Tray.lnk"); }
        }
        internal static string DesktopLink
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Battery Tray.lnk"); }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool uninstall = (args.Length > 0 && args[0].Trim().ToLowerInvariant() == "/uninstall")
                             || Path.GetFileNameWithoutExtension(Application.ExecutablePath).ToLowerInvariant() == "kaldir";
            if (uninstall) Uninstaller.Run();
            else if (Assembly.GetExecutingAssembly().GetManifestResourceStream(ExeName) == null)
                MessageBox.Show("Bu dosya sadece Battery Tray'i kaldırmak içindir. Kurmak için BatteryTrayKurulum.exe'yi aç.", AppName);
            else Application.Run(new SetupForm());
        }

        /// <summary>Çalışan Battery Tray'i kapatır. Sistemde hiçbir ayarı değiştirmediği için güvenle kapatılabilir.</summary>
        internal static void CloseRunning()
        {
            foreach (Process p in Process.GetProcessesByName("BatteryTray"))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
            Thread.Sleep(300);
        }

        /// <summary>Windows'un kendi kısayol oluşturucusu (WScript.Shell) ile .lnk yapar.</summary>
        internal static void CreateShortcut(string linkPath, string target, string workDir, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            Type lt = link.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { workDir });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { description });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { target + ",0" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        internal static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly CheckBox _desktop = new CheckBox();
        private readonly CheckBox _autostart = new CheckBox();
        private readonly CheckBox _launch = new CheckBox();
        private readonly Button _install = new Button();
        private readonly Button _cancel = new Button();
        private readonly Label _status = new Label();

        private static readonly Color Bg = Color.FromArgb(0x16, 0x1A, 0x22);
        private static readonly Color Card = Color.FromArgb(0x22, 0x28, 0x33);
        private static readonly Color Accent = Color.FromArgb(0x3D, 0xD6, 0x8C);
        private static readonly Color Muted = Color.FromArgb(0xAE, 0xB6, 0xC4);

        public SetupForm()
        {
            Text = "Battery Tray Kurulum";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(520, 400);
            BackColor = Bg;
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var icon = new PictureBox { Location = new Point(28, 26), Size = new Size(64, 64), SizeMode = PictureBoxSizeMode.StretchImage };
            try { icon.Image = Icon.ExtractAssociatedIcon(Application.ExecutablePath).ToBitmap(); } catch { }
            var title = new Label { Text = "Battery Tray", Font = new Font("Segoe UI Semibold", 22f), AutoSize = true, Location = new Point(104, 22) };
            var sub = new Label
            {
                Text = "Mouse ve kulaklık şarjı saatin yanında · sürüm " + Program.Version,
                ForeColor = Muted, AutoSize = true, Location = new Point(108, 66)
            };

            var info = new Label
            {
                Text = "Desteklenen: Logitech G ve ATK / VXE / VGN mouse, SteelSeries Arctis Nova 7, " +
                       "Bluetooth mouse ve kulaklıklar (Havit dahil).\n\n" +
                       "Kurulacağı yer: " + Program.InstallDir + "\n" +
                       "Yönetici izni gerekmez. .NET kurmana gerek yok. Oyunlara dokunmaz.",
                ForeColor = Muted, Location = new Point(28, 104), Size = new Size(464, 130), BackColor = Card, Padding = new Padding(10)
            };

            _desktop.Text = "Masaüstüne kısayol koy";
            _desktop.Checked = true;
            _desktop.AutoSize = true;
            _desktop.Location = new Point(30, 242);
            _autostart.Text = "Windows açılınca başlat";
            _autostart.Checked = true;
            _autostart.AutoSize = true;
            _autostart.Location = new Point(30, 268);
            _launch.Text = "Kurulum bitince aç";
            _launch.Checked = true;
            _launch.AutoSize = true;
            _launch.Location = new Point(30, 294);

            _status.Location = new Point(28, 350);
            _status.Size = new Size(240, 40);
            _status.ForeColor = Muted;

            _install.Text = "Kur";
            _install.Size = new Size(110, 38);
            _install.Location = new Point(382, 344);
            _install.FlatStyle = FlatStyle.Flat;
            _install.FlatAppearance.BorderSize = 0;
            _install.BackColor = Accent;
            _install.ForeColor = Color.FromArgb(0x06, 0x1A, 0x10);
            _install.Font = new Font("Segoe UI Semibold", 10.5f);
            _install.Click += delegate { Install(); };

            _cancel.Text = "Vazgeç";
            _cancel.Size = new Size(90, 38);
            _cancel.Location = new Point(284, 344);
            _cancel.FlatStyle = FlatStyle.Flat;
            _cancel.FlatAppearance.BorderColor = Color.FromArgb(0x33, 0x3B, 0x48);
            _cancel.BackColor = Card;
            _cancel.Click += delegate { Close(); };

            AcceptButton = _install;
            CancelButton = _cancel;
            Controls.AddRange(new Control[] { icon, title, sub, info, _desktop, _autostart, _launch, _status, _install, _cancel });

            if (File.Exists(Program.ExePath)) _install.Text = "Güncelle";
        }

        private void Install()
        {
            _install.Enabled = _cancel.Enabled = false;
            _status.Text = "Kuruluyor…";
            Refresh();

            try
            {
                Program.CloseRunning();
                Directory.CreateDirectory(Program.InstallDir);

                // 1) Program (bu kurulum dosyasının içinde gömülü)
                string tmp = Program.ExePath + ".yeni";
                using (Stream src = Assembly.GetExecutingAssembly().GetManifestResourceStream(Program.ExeName))
                using (FileStream dst = File.Create(tmp))
                {
                    byte[] buf = new byte[1 << 20];
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n);
                        Application.DoEvents();
                    }
                }
                if (File.Exists(Program.ExePath)) File.Delete(Program.ExePath);
                File.Move(tmp, Program.ExePath);

                // Eski (çok dosyalı) sürümden kalanlar: artık hepsi tek exe'nin içinde
                foreach (string pattern in new[] { "*.dll", "*.pdb", "BatteryTray.deps.json", "BatteryTray.runtimeconfig.json" })
                    foreach (string f in Directory.GetFiles(Program.InstallDir, pattern))
                        Program.TryDelete(f);

                // 2) Kaldırma programı
                using (Stream src = Assembly.GetExecutingAssembly().GetManifestResourceStream("Kaldir.exe"))
                {
                    if (src == null) throw new InvalidOperationException("Kurulum dosyası bozuk (Kaldir.exe bulunamadı).");
                    using (FileStream dst = File.Create(Program.UninstallerPath)) src.CopyTo(dst);
                }

                // 3) Kısayollar
                Program.CreateShortcut(Program.StartMenuLink, Program.ExePath, Program.InstallDir, Program.AppName);
                if (_desktop.Checked) Program.CreateShortcut(Program.DesktopLink, Program.ExePath, Program.InstallDir, Program.AppName);
                else Program.TryDelete(Program.DesktopLink);

                // 4) Windows açılınca başlat (programın kendi menüsündeki ayarla aynı kayıt)
                using (RegistryKey run = Registry.CurrentUser.CreateSubKey(Program.RunKey))
                {
                    if (_autostart.Checked) run.SetValue(Program.RunName, "\"" + Program.ExePath + "\"");
                    else run.DeleteValue(Program.RunName, false);
                }

                // 5) Windows "Uygulamalar" listesinde görünsün (sadece HKCU)
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Program.UninstallKey))
                {
                    k.SetValue("DisplayName", Program.AppName);
                    k.SetValue("DisplayVersion", Program.Version);
                    k.SetValue("Publisher", Program.AppName);
                    k.SetValue("DisplayIcon", Program.ExePath);
                    k.SetValue("InstallLocation", Program.InstallDir);
                    k.SetValue("UninstallString", "\"" + Program.UninstallerPath + "\" /uninstall");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)(new FileInfo(Program.ExePath).Length / 1024), RegistryValueKind.DWord);
                }

                _status.Text = "✓ Kurulum tamamlandı.";
                if (_launch.Checked)
                    Process.Start(new ProcessStartInfo(Program.ExePath) { WorkingDirectory = Program.InstallDir, UseShellExecute = true });
                MessageBox.Show(this,
                    "Battery Tray kuruldu.\n\nPil yüzdeleri saatin yanında görünür. Simge gizliyse ^ okuna tıkla.\n" +
                    "Ayarlar için simgeye sağ tıkla.",
                    Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                _status.Text = "✗ Kurulamadı.";
                MessageBox.Show(this, "Kurulum tamamlanamadı:\n" + ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                _install.Enabled = _cancel.Enabled = true;
            }
        }
    }

    internal static class Uninstaller
    {
        public static void Run()
        {
            if (MessageBox.Show("Battery Tray bilgisayarından kaldırılsın mı?", Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question)
                != DialogResult.Yes) return;

            bool deleteSettings = MessageBox.Show(
                "Ayarların da silinsin mi?\n(Hayır dersen tekrar kurduğunda ayarların aynen kalır.)",
                Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

            Program.CloseRunning();
            Program.TryDelete(Program.StartMenuLink);
            Program.TryDelete(Program.DesktopLink);
            Program.TryDelete(Program.ExePath);
            try
            {
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(Program.RunKey, true))
                    if (run != null) run.DeleteValue(Program.RunName, false);
            }
            catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Program.UninstallKey, false); } catch { }
            if (deleteSettings)
            {
                try
                {
                    string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BatteryTray");
                    if (Directory.Exists(data)) Directory.Delete(data, true);
                }
                catch { }
            }

            MessageBox.Show("Battery Tray kaldırıldı.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);

            // Kaldir.exe çalışırken kendini silemez: kapandıktan sonra sildir
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe",
                    "/c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + Program.UninstallerPath + "\" & rmdir \"" + Program.InstallDir + "\"")
                { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = false });
            }
            catch { }
        }
    }
}
