param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$ruleName = 'Jus Sync - controle no Wi-Fi privado'

try {
    $old = Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue
    if ($old) { $old | Remove-NetFirewallRule }
    if (-not $Remove) {
        $programPath = Join-Path $PSScriptRoot 'app\JusSync.exe'
        if (-not (Test-Path -LiteralPath $programPath)) { throw 'JusSync.exe não encontrado.' }
        New-NetFirewallRule -Name $ruleName -DisplayName 'Jus Sync - controle no Wi-Fi privado' `
            -Direction Inbound -Action Allow -Enabled True -Program $programPath `
            -Profile Private -InterfaceType Wireless -Protocol TCP `
            -LocalPort '48291-48322' -RemoteAddress LocalSubnet -EdgeTraversalPolicy Block | Out-Null
    }
    exit 0
}
catch { Write-Error $_; exit 1 }
