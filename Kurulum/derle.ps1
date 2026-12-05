# Battery Tray dağıtım paketini hazırlar. Kullanım (proje klasöründe):  powershell -ExecutionPolicy Bypass -File Kurulum\derle.ps1
# Çıktı: Dagitim\BatteryTrayKurulum.exe (kurulum) ve Dagitim\BatteryTray.exe (kurmadan çalışan tek dosya)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root 'Dagitim'
$tek  = Join-Path $dist '_tek'
$env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')

# 1) Tek dosya, .NET gerektirmeyen BatteryTray.exe (win-x64, self-contained, sıkıştırılmış)
if (Test-Path $tek) { Remove-Item $tek -Recurse -Force }
dotnet publish (Join-Path $root 'BatteryTray.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -o $tek -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish başarısız' }

# 2) Kurulum programı: .NET Framework 4.x derleyicisi (her Windows'ta var), BatteryTray.exe içine gömülür
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$common = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu',
    "/win32icon:$(Join-Path $root 'Assets\app.ico')", "/win32manifest:$(Join-Path $PSScriptRoot 'kurulum.manifest')",
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll')
$kaldir = Join-Path $tek 'Kaldir.exe'
& $csc @common "/out:$kaldir" (Join-Path $PSScriptRoot 'BatteryTrayKurulum.cs')
if ($LASTEXITCODE -ne 0) { throw 'Kaldir.exe derlenemedi' }
& $csc @common "/out:$(Join-Path $dist 'BatteryTrayKurulum.exe')" `
    "/resource:$(Join-Path $tek 'BatteryTray.exe'),BatteryTray.exe" "/resource:$kaldir,Kaldir.exe" `
    (Join-Path $PSScriptRoot 'BatteryTrayKurulum.cs')
if ($LASTEXITCODE -ne 0) { throw 'Kurulum derlenemedi' }

Copy-Item (Join-Path $tek 'BatteryTray.exe') (Join-Path $dist 'BatteryTray.exe') -Force
Remove-Item $tek -Recurse -Force
Get-ChildItem $dist -File | ForEach-Object { '{0,-20} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
