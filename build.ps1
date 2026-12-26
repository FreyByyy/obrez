# Собирает portable-архив и установщик в папку dist.
#   .\build.ps1                          ffmpeg берётся из PATH
#   .\build.ps1 -Ffmpeg C:\ffmpeg\bin    или из указанной папки
# Нужны .NET SDK 10 и Inno Setup 6 (winget install JRSoftware.InnoSetup).
param([string]$Ffmpeg)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content src\Obrez.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $Ffmpeg) { $Ffmpeg = Split-Path (Get-Command ffmpeg.exe).Source }
foreach ($f in 'ffmpeg.exe', 'ffprobe.exe') { if (-not (Test-Path "$Ffmpeg\$f")) { throw "$f not found in $Ffmpeg" } }
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found' }

$dist = Join-Path $PSScriptRoot 'dist'
$app = Join-Path $dist 'Obrez'
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }

# Программа вместе с .NET: на чужом компьютере ничего ставить не нужно
dotnet publish src\Obrez.csproj -c Release -r win-x64 --self-contained -o $app -v q -p:PublishSingleFile=true -p:DebugType=none
if ($LASTEXITCODE) { throw 'dotnet publish failed' }

New-Item "$app\ffmpeg" -ItemType Directory | Out-Null
Copy-Item "$Ffmpeg\ffmpeg.exe", "$Ffmpeg\ffprobe.exe" "$app\ffmpeg"
$license = Join-Path (Split-Path $Ffmpeg) 'LICENSE.txt'
if (-not (Test-Path $license)) { throw "ffmpeg LICENSE.txt not found: $license" }
Copy-Item $license "$app\ffmpeg\LICENSE.txt"
Copy-Item THIRD-PARTY.md $app
& "$Ffmpeg\ffmpeg.exe" -version | Set-Content "$app\ffmpeg\VERSION.txt" -Encoding utf8

# Архив и установщик собираются одновременно
$zip = Start-Process "$env:SystemRoot\System32\tar.exe" "-a -c -f `"$dist\Obrez-$version-portable.zip`" -C `"$dist`" Obrez" -NoNewWindow -PassThru
$null = $zip.Handle   # без этого PowerShell 5.1 теряет код завершения
& $iscc /Q "/DVersion=$version" "/DSource=$app" "/DOutput=$dist" installer\Obrez.iss
if ($LASTEXITCODE) { throw 'Inno Setup failed' }
$zip.WaitForExit()
if ($zip.ExitCode) { throw 'zip failed' }

Get-ChildItem $dist -File | ForEach-Object { '{0}  {1:0} MB  {2}' -f $_.Name, ($_.Length / 1MB), (Get-FileHash $_.FullName).Hash }
