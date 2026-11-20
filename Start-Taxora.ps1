# Start Taxora's local development stack on Windows PowerShell.
# No schema migrations, container resets or volume deletions.
param(
    [switch]$ApiOnly,
    [switch]$SkipDatabase
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSCommandPath
Set-Location -LiteralPath $root

function Test-TcpPort([int]$Port) {
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $result = $client.BeginConnect('127.0.0.1', $Port, $null, $null)
        if (-not $result.AsyncWaitHandle.WaitOne(500)) { return $false }
        $client.EndConnect($result)
        return $true
    } catch {
        return $false
    } finally {
        $client.Close()
    }
}

function Test-ApiHealth {
    try {
        $response = Invoke-RestMethod -Uri 'http://localhost:5080/api/health' -TimeoutSec 2
        return $response.status -eq 'ok'
    } catch {
        return $false
    }
}

foreach ($name in @('dotnet', 'npm')) {
    if ($name -eq 'npm' -and $ApiOnly) { continue }
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) {
        throw "Saknar $name. Installera verktyget och prova igen."
    }
}
if (-not (Test-Path (Join-Path $root 'api/Taxora.Api/Taxora.Api.csproj'))) {
    throw 'Taxora API-projektet hittades inte. Kör från projektets rotmapp.'
}

Write-Host '[Taxora] Kontrollerar PostgreSQL...' -ForegroundColor Cyan
if (-not $SkipDatabase -and -not (Test-TcpPort 5432)) {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw 'PostgreSQL svarar inte på port 5432 och Docker hittades inte. Starta din befintliga databas först.'
    }
    Write-Host '[Taxora] Ingen databas lyssnar på 5432. Startar docker compose postgres utan att röra data.'
    & docker compose up -d postgres
    if ($LASTEXITCODE -ne 0) {
        throw 'Kunde inte starta PostgreSQL. Kontrollera Docker Desktop och vilken databas/port du använder.'
    }

    $dbReady = $false
    for ($i = 0; $i -lt 20; $i++) {
        if (Test-TcpPort 5432) { $dbReady = $true; break }
        Start-Sleep -Seconds 1
    }
    if (-not $dbReady) { throw 'PostgreSQL startade inte på 5432. Kontrollera docker compose ps.' }
} elseif (Test-TcpPort 5432) {
    Write-Host '[Taxora] Port 5432 används redan. Återanvänder befintlig PostgreSQL; inga nya containrar startas.'
} else {
    Write-Warning 'Databaskontrollen hoppades över. API:t kräver en fungerande databasanslutning.'
}

# Child scripts are generated only on this machine; secrets stay in local configuration.
$launcherDir = Join-Path $root '.local/launcher'
New-Item -ItemType Directory -Path $launcherDir -Force | Out-Null

if (Test-TcpPort 5080) {
    if (Test-ApiHealth) {
        Write-Host '[Taxora] API:t kör redan på http://localhost:5080'
    } else {
        throw 'Port 5080 används av något annat än ett fungerande Taxora-API. Stäng den processen först.'
    }
} else {
    $apiFile = Join-Path $launcherDir 'api.ps1'
    @'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
Write-Host 'Taxora API – http://localhost:5080' -ForegroundColor Cyan
dotnet run --no-launch-profile --project .\api\Taxora.Api --urls http://localhost:5080
'@ | Set-Content -LiteralPath $apiFile -Encoding UTF8

    Start-Process -FilePath 'powershell.exe' -WorkingDirectory $root -ArgumentList @(
        '-NoExit', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $apiFile + '"')
    )
    Write-Host '[Taxora] API-fönstret öppnat.'
}

if (-not $ApiOnly) {
    if (Test-TcpPort 5173) {
        Write-Warning 'Port 5173 används redan. Startar inte ett andra React-fönster.'
    } else {
        if (-not (Test-Path (Join-Path $root 'node_modules/.bin/vite.cmd'))) {
            Write-Host '[Taxora] Installerar saknade npm-beroenden ...'
            & npm.cmd ci
            if ($LASTEXITCODE -ne 0) { throw 'npm ci misslyckades.' }
        }
        $webFile = Join-Path $launcherDir 'web.ps1'
        @'
Write-Host 'Taxora React – http://localhost:5173' -ForegroundColor Cyan
npm.cmd run dev -- --port 5173 --strictPort
'@ | Set-Content -LiteralPath $webFile -Encoding UTF8

        Start-Process -FilePath 'powershell.exe' -WorkingDirectory $root -ArgumentList @(
            '-NoExit', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $webFile + '"')
        )
        Write-Host '[Taxora] React-fönstret öppnat.'
    }
}

Write-Host ''
Write-Host 'API: http://localhost:5080/api/health'
if (-not $ApiOnly) { Write-Host 'Portal: http://localhost:5173/portal' }
Write-Host 'Behåll terminalfönstren öppna. Stäng dem för att stoppa tjänsterna.'
Write-Warning 'Skriptet ändrar inte databasschemat. Har du äldre v3/v4-tabeller krävs separat säker migrering.'
