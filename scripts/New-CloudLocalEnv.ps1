# Generates fresh, stable local-only secrets. Do NOT overwrite the file after
# creating sessions or accounts: changing keys invalidates encrypted data.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root '.env.cloud-local'
if (Test-Path -LiteralPath $target) {
    throw ".env.cloud-local finns redan. Behåll befintliga hemligheter och sessionsnycklar."
}
function New-Secret {
    param([int]$Bytes = 32)
    $buffer = [byte[]]::new($Bytes)
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buffer) } finally { $rng.Dispose() }
    return ([System.BitConverter]::ToString($buffer)).Replace('-', '')
}
function New-KeyBase64 {
    $buffer = [byte[]]::new(32)
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($buffer) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($buffer)
}
# Evaluate each secret before building the output array. Windows PowerShell
# treats comma-separated unparenthesized expressions differently from pwsh.
$dbPassword = New-Secret
$workerSecret = New-Secret
$sessionKey = New-KeyBase64
$hmacKey = New-Secret
$otpSecret = New-Secret
$previewPassword = New-Secret 24
$lines = @(
    '# ENDAST lokalt på den här datorn. GITIGNORE skyddar den här filen.'
    '# Rapportarkivet och Åkarnet-sessionerna blir oläsliga om nyckeln försvinner.'
    ("TAXORA_LOCAL_DB_PASSWORD={0}" -f $dbPassword)
    ("TAXORA_LOCAL_WORKER_SECRET={0}" -f $workerSecret)
    ("TAXORA_LOCAL_SESSION_KEY={0}" -f $sessionKey)
    ("TAXORA_LOCAL_HMAC_KEY={0}" -f $hmacKey)
    ("TAXORA_LOCAL_OTP_SECRET={0}" -f $otpSecret)
    ("TAXORA_LOCAL_PREVIEW_PASSWORD={0}" -f $previewPassword)
    '# Lägg in Resend-nyckeln själv. Den krävs när API kör i Production.'
    '# Använd helst en separat Resend-nyckel begränsad till stagingdomänen.'
    'TAXORA_LOCAL_RESEND_API_KEY='
    'TAXORA_LOCAL_RESEND_FROM=Taxora <login@taxora.se>'
)
[System.IO.File]::WriteAllText($target, ($lines -join [Environment]::NewLine) +
    [Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))
Write-Host 'Skapade .env.cloud-local med separata lokala nycklar.' -ForegroundColor Green
Write-Host 'Öppna .env.cloud-local och fyll i TAXORA_LOCAL_RESEND_API_KEY innan Docker Compose startas.'
Write-Host 'Spara filen privat. Låt den aldrig hamna i Git eller i chatten.'
