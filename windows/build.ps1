param(
    [switch]$Check,
    [switch]$CheckOnly,
    [string]$RegionalSnapshot
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$schedule = Join-Path $PSScriptRoot 'Schedule.cs'
$regions = Join-Path $PSScriptRoot 'RegionSelection.cs'
$reminders = Join-Path $PSScriptRoot 'OutageReminders.cs'
$updates = Join-Path $PSScriptRoot 'WindowsUpdate.cs'
$toast = Join-Path $PSScriptRoot 'UpdateToast.cs'
$references = '/reference:System.Net.Http.dll', '/reference:System.Web.Extensions.dll'
$framework = Split-Path -Parent $compiler
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$references += foreach ($name in 'System.Runtime.dll', 'System.Runtime.WindowsRuntime.dll') { '/reference:' + (Join-Path $framework $name) }
$references += foreach ($name in 'Windows.UI.winmd', 'Windows.Data.winmd', 'Windows.Foundation.winmd') { '/reference:' + (Join-Path $metadata $name) }
$app = Join-Path $PSScriptRoot 'Faza.exe'

if (-not $CheckOnly) {
    & $compiler /nologo /utf8output /codepage:65001 /target:winexe /optimize+ /warnaserror+ @references `
        /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:Accessibility.dll `
        "/out:$app" $schedule $regions $reminders $updates $toast (Join-Path $PSScriptRoot 'Widget.cs') `
        (Join-Path $PSScriptRoot 'Flyout.cs') (Join-Path $PSScriptRoot 'SetupDialog.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Windows widget build failed.' }
    Write-Output $app
}

if ($Check -or $CheckOnly -or $RegionalSnapshot) {
    $testApp = Join-Path ([IO.Path]::GetTempPath()) ('SvitloScheduleCheck-' + [guid]::NewGuid() + '.exe')
    try {
        & $compiler /nologo /utf8output /codepage:65001 /warnaserror+ @references `
            "/out:$testApp" $schedule $regions $reminders $updates $toast (Join-Path $PSScriptRoot 'ScheduleCheck.cs')
        if ($LASTEXITCODE -ne 0) { throw 'Schedule check build failed.' }
        $testArgs = @((Join-Path $PSScriptRoot 'tests\fixtures\official-group12-fixture.html'))
        if ($RegionalSnapshot) { $testArgs += (Resolve-Path -LiteralPath $RegionalSnapshot).Path }
        & $testApp @testArgs
        if ($LASTEXITCODE -ne 0) { throw 'Schedule checks failed.' }
    } finally {
        if (Test-Path -LiteralPath $testApp) { Remove-Item -LiteralPath $testApp }
    }
}
