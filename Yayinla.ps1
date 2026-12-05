# Battery Tray'in yeni sürümünü GitHub'da yayınlar.
# Kullanım (proje klasöründe):  powershell -ExecutionPolicy Bypass -File Yayinla.ps1
# Yaptıkları: sürüm numarasını sorar → BatteryTray.csproj ve kurulumdaki sürümü günceller → derler (Kurulum\derle.ps1)
#             → değişiklikleri GitHub'a gönderir → yeni Release oluşturur (BatteryTray.exe + BatteryTrayKurulum.exe).
# İndirme bağlantısı hep en yeni sürümü verir: https://github.com/<kullanıcı>/BatteryTray/releases/latest/download/BatteryTray.exe
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')

foreach ($tool in 'git', 'gh', 'dotnet') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool bulunamadı. Önce onu kur." }
}
gh auth status *> $null
if ($LASTEXITCODE -ne 0) { throw 'GitHub''a giriş yapılmamış. Önce şunu çalıştır:  gh auth login' }

# 1) Sürüm numarası
$csproj = Join-Path $PSScriptRoot 'BatteryTray.csproj'
$current = ([xml](Get-Content $csproj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Host "Şu anki sürüm: $current" -ForegroundColor Cyan
$version = (Read-Host 'Yeni sürüm numarası (ör. 1.0.1)').Trim().TrimStart('v')
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Sürüm 1.2.3 biçiminde olmalı (yazdığın: '$version')." }
$tag = "v$version"
if (git tag --list $tag) { throw "$tag zaten var. Başka bir numara seç." }
$notes = Read-Host 'Bu sürümde ne değişti? (kısa, boş bırakabilirsin)'
if (-not $notes) { $notes = "Battery Tray $tag" }

# 2) Sürümü dosyalara yaz
$t = [IO.File]::ReadAllText($csproj)
$t = [regex]::Replace($t, '<Version>[^<]*</Version>', "<Version>$version</Version>")
[IO.File]::WriteAllText($csproj, $t, (New-Object Text.UTF8Encoding $true))
$setup = Join-Path $PSScriptRoot 'Kurulum\BatteryTrayKurulum.cs'
$s = [IO.File]::ReadAllText($setup)
$s = [regex]::Replace($s, 'internal const string Version = "[^"]*";', "internal const string Version = `"$version`";")
[IO.File]::WriteAllText($setup, $s, (New-Object Text.UTF8Encoding $true))

# 3) Derle (tek dosya BatteryTray.exe + kurulum)
Write-Host 'Derleniyor (birkaç dakika sürebilir)...' -ForegroundColor Cyan
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Kurulum\derle.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız.' }
$exe = Join-Path $PSScriptRoot 'Dagitim\BatteryTray.exe'
$setupExe = Join-Path $PSScriptRoot 'Dagitim\BatteryTrayKurulum.exe'

# 4) Kodu GitHub'a gönder
git add -A
git commit -m "Battery Tray $tag" | Out-Null
git tag $tag
git push origin HEAD --tags
if ($LASTEXITCODE -ne 0) { throw 'git push başarısız.' }

# 5) Release
gh release create $tag $exe $setupExe --title "Battery Tray $tag" --notes $notes --latest
if ($LASTEXITCODE -ne 0) { throw 'Release oluşturulamadı.' }

$repo = gh repo view --json url -q .url
Write-Host ''
Write-Host "✓ Battery Tray $tag yayınlandı." -ForegroundColor Green
Write-Host "İndirme bağlantısı: $repo/releases/latest/download/BatteryTray.exe"
