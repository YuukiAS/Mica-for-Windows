[CmdletBinding()]
param(
    [string] $Artifacts = $(if ($env:MICA_OUT) { $env:MICA_OUT } else { Join-Path $PSScriptRoot 'artifacts' }),
    [string] $Output = (Join-Path $Artifacts ('probe-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff')))
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Artifacts 'bin\Mica.Displays.Preview\release\Mica.Displays.Preview.exe'
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$process = Start-Process -FilePath $exe -ArgumentList "--verify `"$dir`"" -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(30000)) {
    throw "Timed out. Inspect PID $($process.Id) and end only the matching hidden test instance '$exe --verify $dir'."
}
$report = Join-Path $dir 'result.txt'
$result = if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Raw }
if ($process.ExitCode -ne 0 -or $result -notlike 'PASS *') {
    throw "WPF exit $($process.ExitCode) $result"
}
foreach ($image in 'repaired.png','pending.png','rollback.png','blocked.png','mixed.png') {
    if (!(Test-Path -LiteralPath (Join-Path $dir $image))) { throw "Missing $image" }
}
Write-Output "$($result.Trim()) | $dir"
