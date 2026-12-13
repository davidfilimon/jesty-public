param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$File
)

# Signs one Windows binary with the certificate configured through the
# environment, so the release pipeline works without secrets in the repository.
#
# Azure Trusted Signing (recommended):
#   AZURE_TENANT_ID, AZURE_CLIENT_ID, AZURE_CLIENT_SECRET,
#   AZURE_CODE_SIGNING_ENDPOINT, AZURE_CODE_SIGNING_ACCOUNT, AZURE_CERTIFICATE_PROFILE
#   Needs `cargo install trusted-signing-cli` on the runner.
#
# PFX certificate (Signtool):
#   WINDOWS_CERT_PFX_BASE64, WINDOWS_CERT_PASSWORD
#
# Without either the binary is left unsigned and the build continues, so local
# builds still work. Users then see the SmartScreen warning.

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $File)) {
    Write-Error "File to sign was not found: $File"
    exit 1
}

# Azure needs every one of these; a half-configured secret set would otherwise
# invoke the CLI with an empty endpoint and fail confusingly.
$azureVars = @(
    'AZURE_TENANT_ID',
    'AZURE_CLIENT_ID',
    'AZURE_CLIENT_SECRET',
    'AZURE_CODE_SIGNING_ENDPOINT',
    'AZURE_CODE_SIGNING_ACCOUNT',
    'AZURE_CERTIFICATE_PROFILE'
)
$azurePresent = @($azureVars | Where-Object {
    -not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($_))
})
if ($azurePresent.Count -gt 0) {
    $azureMissing = @($azureVars | Where-Object {
        [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($_))
    })
    if ($azureMissing.Count -gt 0) {
        Write-Error ("Azure signing is partially configured; missing: " + ($azureMissing -join ', '))
        exit 1
    }
}

function Get-SignTool {
    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (-not (Test-Path $sdkRoot)) {
        return $null
    }

    return Get-ChildItem -Path $sdkRoot -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}

if ($env:AZURE_TENANT_ID -and $env:AZURE_CODE_SIGNING_ACCOUNT -and $env:AZURE_CERTIFICATE_PROFILE) {
    Write-Host "Signing $File with Azure Trusted Signing"
    & trusted-signing-cli `
        -e $env:AZURE_CODE_SIGNING_ENDPOINT `
        -a $env:AZURE_CODE_SIGNING_ACCOUNT `
        -c $env:AZURE_CERTIFICATE_PROFILE `
        $File
    exit $LASTEXITCODE
}

if ($env:WINDOWS_CERT_PFX_BASE64 -and $env:WINDOWS_CERT_PASSWORD) {
    $signTool = Get-SignTool
    if (-not $signTool) {
        Write-Error 'signtool.exe was not found. Install the Windows SDK on the runner.'
        exit 1
    }

    $tempDir = $env:RUNNER_TEMP
    if ([string]::IsNullOrWhiteSpace($tempDir)) {
        $tempDir = [IO.Path]::GetTempPath()
    }
    $pfx = Join-Path $tempDir 'jesty-signing.pfx'
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:WINDOWS_CERT_PFX_BASE64))
    try {
        Write-Host "Signing $File with $signTool"
        & $signTool sign /fd SHA256 /f $pfx /p $env:WINDOWS_CERT_PASSWORD `
            /tr 'http://timestamp.digicert.com' /td SHA256 $File
        if ($LASTEXITCODE -ne 0) {
            Write-Error "signtool failed with exit code $LASTEXITCODE"
            exit $LASTEXITCODE
        }
        exit 0
    }
    finally {
        Remove-Item $pfx -Force -ErrorAction SilentlyContinue
    }
}

Write-Warning "No Windows signing certificate configured; $File stays unsigned."
exit 0
