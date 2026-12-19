param([string]$Nsis = 'makensis')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root 'dist'
$payload = Join-Path $dist 'win-x64'
$target = Join-Path $dist 'JusSync_V1.2.0_Setup_x64.exe'

dotnet publish (Join-Path $root 'src/JusSync.Windows/JusSync.Windows.csproj') `
  -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -p:SatelliteResourceLanguages=pt-BR -o $payload
if ($LASTEXITCODE -ne 0) { throw "Falha ao publicar o aplicativo ($LASTEXITCODE)." }

Push-Location $PSScriptRoot
try {
    & $Nsis "/DPAYLOAD=$payload" "/DDESTINATION=$target" JusSync.nsi
    if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar o instalador ($LASTEXITCODE)." }
} finally { Pop-Location }

Get-FileHash $target -Algorithm SHA256
