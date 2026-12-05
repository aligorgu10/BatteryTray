<p align="center">
  <img src="docs/logo.png" width="110" alt="Battery Tray">
</p>

<h1 align="center">Battery Tray</h1>
<p align="center">Kablosuz mouse ve kulaklık şarjı Windows görev çubuğunda · Windows 10 / 11</p>

<p align="center">
  <a href="https://github.com/aligorgu10/BatteryTray/releases/latest/download/BatteryTrayKurulum.exe"><b>⬇ İndir (kurulum)</b></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/aligorgu10/BatteryTray/releases/latest/download/BatteryTray.exe">kurmadan çalışan sürüm</a>
  &nbsp;·&nbsp;
  <a href="https://aligorgu10.github.io/BatteryTray/">Tanıtım sayfası</a>
</p>

---

## Neler yapar?
- Mouse ve kulaklık yüzdesini saatin yanında yazıyla gösterir (tepsi simgeleri de var).
- Pil azalınca iki seviyede uyarır (sesli), şarj dolunca haber verir.
- Açık/koyu görev çubuğuna ve ekran ölçeğine uyar.

## Desteklenen cihazlar
| Marka | Bağlantı | Durum |
|---|---|---|
| Logitech G (HID++ 2.0) | LIGHTSPEED alıcı, kablo | ✓ |
| ATK / VXE / VGN mouse | 2.4G alıcı, kablo | yeni, deneniyor |
| SteelSeries Arctis Nova 7 ailesi | USB kablosuz alıcı | ✓ |
| Bluetooth mouse ve kulaklıklar (Havit dahil) | Bluetooth (Windows'un pil bilgisi) | ✓ |

Cihazın görünmüyorsa: tepsi simgesine sağ tık → **Cihazım görünmüyor → Cihaz raporu oluştur**.
Rapor; bağlı cihazların marka/ürün numaralarını içerir, seri numarası ya da kullanıcı adı içermez.

## Güvenli mi?
Oyunlara dokunmaz: süreç açmaz, bellek okumaz, tuş/fare göndermez, sürücü kurmaz, oyunların üstüne çizim yapmaz.
Cihazlara sadece pil sorgusu gönderir, hiçbir ayarı değiştirmez. Yönetici izni istemez.

## Kurulum
1. [BatteryTrayKurulum.exe](https://github.com/aligorgu10/BatteryTray/releases/latest/download/BatteryTrayKurulum.exe)'yi indir, çift tıkla.
2. Mavi Windows uyarısı çıkarsa **Ek bilgi** → **Yine de çalıştır** (program imzalı olmadığı için çıkar).
3. **Kur**.

## Derleme (geliştiriciler için)
.NET 8 SDK gerekir: `dotnet build`
Dağıtım paketi: `powershell -ExecutionPolicy Bypass -File Kurulum\derle.ps1`
Yeni sürüm yayınlamak: `powershell -ExecutionPolicy Bypass -File Yayinla.ps1`

## Teşekkürler
ATK / VXE / VGN pil sorgusunun bayt düzeni şu açık kaynak çalışmalardan öğrenildi (kod sıfırdan yazıldı):
[Ixpolyo/wireless-battery-overlay](https://github.com/Ixpolyo/wireless-battery-overlay) (MIT),
[Lkig/ATK-A9-Battery](https://github.com/Lkig/ATK-A9-Battery) (MIT).

## İletişim
Discord: **xrelann**
