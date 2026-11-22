param([string]$Destination)
$ErrorActionPreference = 'Stop'
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (-not $Destination) { $Destination = Join-Path $Repository 'native/downloads' }
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$Lock = Get-Content -LiteralPath (Join-Path $Repository 'native/dependencies.lock.json') -Raw | ConvertFrom-Json
foreach ($Dependency in $Lock.dependencies) {
    $Archive = Join-Path $Destination $Dependency.archive
    if (Test-Path -LiteralPath $Archive) {
        if ((Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash -ieq $Dependency.sha256) {
            Write-Host "Verified cached $($Dependency.name) $($Dependency.version)"
            continue
        }
        throw "Existing dependency archive hash mismatch; left untouched: $Archive"
    }
    $Temporary = $Archive + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        Invoke-WebRequest -Uri $Dependency.url -OutFile $Temporary -TimeoutSec 600
        if ((Get-FileHash -LiteralPath $Temporary -Algorithm SHA256).Hash -ine $Dependency.sha256) {
            throw "Downloaded dependency archive hash mismatch: $($Dependency.name)"
        }
        Move-Item -LiteralPath $Temporary -Destination $Archive
        Write-Host "Downloaded and verified $($Dependency.name) $($Dependency.version)"
    }
    finally { if (Test-Path -LiteralPath $Temporary) { Remove-Item -LiteralPath $Temporary } }
}
