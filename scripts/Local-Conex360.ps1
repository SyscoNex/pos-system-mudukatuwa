param(
    [ValidateSet('Start', 'Stop', 'Status')]
    [string]$Action = 'Start',
    [switch]$DatabaseOnly
)

$ErrorActionPreference = 'Stop'
if ($DatabaseOnly -and $Action -ne 'Start') {
    throw '-DatabaseOnly applies to Start.'
}
$repo = Split-Path $PSScriptRoot -Parent
$compose = @(
    'compose', '-p', 'conex360'
    '-f', (Join-Path $repo 'infrastructure/compose.auth-review.yaml')
    '-f', (Join-Path $repo 'infrastructure/compose.workbench.yaml')
    '--profile', 'database-approved', '--profile', 'runtime'
)

# Start existing containers with their existing feature flags and database volume.
# Setup, rebuilds and migrations remain explicit operations.
switch ($Action) {
    'Start' {
        docker @compose start --wait --wait-timeout 60 mysql
        if ($LASTEXITCODE -ne 0) { throw 'Could not start the existing local MySQL container.' }
        if ($DatabaseOnly) {
            Write-Host 'MySQL Workbench: 127.0.0.1:3307'
            return
        }
        docker @compose start api frontend proxy
        if ($LASTEXITCODE -ne 0) { throw 'Could not start the existing local app containers.' }
        Write-Host 'Conex360: http://127.0.0.1:3602/login'
        Write-Host 'MySQL Workbench: 127.0.0.1:3307'
    }
    'Stop' {
        docker @compose stop proxy frontend api mysql
        if ($LASTEXITCODE -ne 0) { throw 'Could not stop the local Conex360 project.' }
    }
    'Status' {
        docker @compose ps --all mysql api frontend proxy
        if ($LASTEXITCODE -ne 0) { throw 'Could not read local Conex360 status.' }
    }
}
