param([switch]$Sign)

$ErrorActionPreference = 'Stop'
$tools = Join-Path $PSScriptRoot '.tools'
$dotnet = Join-Path $tools 'dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_HOME = Join-Path $tools 'cli'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:NUGET_PACKAGES = Join-Path $tools 'nuget'
$buildTools = Join-Path $env:NUGET_PACKAGES 'microsoft.windows.sdk.buildtools\10.0.28000.2957\bin\10.0.28000.0\x64'
$dist = Join-Path $PSScriptRoot 'dist'
$staging = Join-Path $dist 'payload'
$package = Join-Path $dist 'Faza-LockScreen.msix'

& $dotnet publish (Join-Path $PSScriptRoot 'SvitloLockScreen.csproj') -c Release -r win-x64 -o $staging --nologo
if ($LASTEXITCODE -ne 0) { throw 'Provider build failed.' }

$report = Join-Path $dist 'check.txt'
$testRun = Start-Process -FilePath (Join-Path $staging 'SvitloLockScreen.exe') `
    -ArgumentList @('--check', ('"{0}"' -f $report)) -WindowStyle Hidden -Wait -PassThru
if ($testRun.ExitCode -ne 0) { throw "Provider check failed with exit code $($testRun.ExitCode)." }

Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AppxManifest.xml') -Destination $staging -Force
$destinationAssets = Join-Path $staging 'Assets'
New-Item -ItemType Directory -Path $destinationAssets -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Assets') -File | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $destinationAssets -Force
}
Copy-Item -LiteralPath ([IO.Path]::ChangeExtension($report, '.png')) -Destination (Join-Path $destinationAssets 'Preview.png') -Force
& (Join-Path $buildTools 'makeappx.exe') pack /d $staging /p $package /o | Select-Object -Last 10
if ($LASTEXITCODE -ne 0) { throw 'MSIX packaging failed.' }

if ($Sign) {
    [xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw
    $publisher = [string]$manifest.Package.Identity.Publisher
    $label = 'Svitlo Poruch Lock Screen local signing'
    $certificate = Get-ChildItem -Path Cert:\CurrentUser\My -CodeSigningCert | Where-Object {
        $_.Subject -eq $publisher -and $_.FriendlyName -eq $label -and $_.NotAfter -gt [datetime]::Now.AddDays(7)
    } | Select-Object -First 1
    if (-not $certificate) {
        $certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject $publisher -FriendlyName $label `
            -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy NonExportable -HashAlgorithm SHA256
    }
    & (Join-Path $buildTools 'signtool.exe') sign /fd SHA256 /sha1 $certificate.Thumbprint $package
    if ($LASTEXITCODE -ne 0) { throw 'MSIX signing failed.' }
    $publicCertificate = Join-Path $dist 'Faza-Local.cer'
    Export-Certificate -Cert $certificate -FilePath $publicCertificate -Force | Out-Null
}
Get-Item -LiteralPath $package
