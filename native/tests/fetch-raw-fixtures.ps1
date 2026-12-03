param([string]$Destination)
$ErrorActionPreference = 'Stop'
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (-not $Destination) { $Destination = Join-Path $Repository 'artifacts/test-results/raw-samples' }
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
$Manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'raw-fixtures.json') -Raw | ConvertFrom-Json
foreach ($Fixture in $Manifest.fixtures) {
    $Path = Join-Path $Destination $Fixture.file
    if (Test-Path -LiteralPath $Path) {
        if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ieq $Fixture.sha256) { Write-Host "Verified cached $($Fixture.file)"; continue }
        throw "Existing fixture hash mismatch; left untouched: $Path"
    }
    $Temporary = $Path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        for ($Attempt = 1; $Attempt -le 3; $Attempt++) {
            try {
                Invoke-WebRequest -Uri $Fixture.url -OutFile $Temporary -TimeoutSec 600
                break
            }
            catch {
                if ($Attempt -eq 3) { throw }
                Write-Warning "Download of $($Fixture.file) failed. Retrying ($Attempt/3): $($_.Exception.Message)"
                Start-Sleep -Seconds 5
            }
        }
        if ((Get-FileHash -LiteralPath $Temporary -Algorithm SHA256).Hash -ine $Fixture.sha256) { throw "Downloaded fixture hash mismatch: $($Fixture.file)" }
        Move-Item -LiteralPath $Temporary -Destination $Path
        Write-Host "Downloaded and verified $($Fixture.file) (CC0, raw.pixls.us #$($Fixture.repositoryId))"
    }
    finally { if (Test-Path -LiteralPath $Temporary) { Remove-Item -LiteralPath $Temporary } }
}
