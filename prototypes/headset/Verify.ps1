[CmdletBinding()]
param(
    [string] $Artifacts = $(if ($env:MICA_OUT) { $env:MICA_OUT } else { Join-Path $PSScriptRoot 'artifacts' }),
    [string] $Output = (Join-Path $Artifacts ('probe-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff')))
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Artifacts 'bin\Mica.Headset.Simulator\release\Mica.Headset.Simulator.exe'
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$process = Start-Process -FilePath $exe -ArgumentList "--verify `"$dir`"" -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(30000)) {
    throw "Hidden WPF check timed out. Before retrying, check PID $($process.Id) and end only the hidden test process whose command line matches '$exe --verify $dir'."
}
$report = Join-Path $dir 'result.txt'
$result = if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Raw }
if ($process.ExitCode -ne 0 -or $result -notlike 'PASS *') {
    throw "WPF exit $($process.ExitCode) $result"
}
foreach ($image in 'accepted.png','paused.png') {
    if (!(Test-Path -LiteralPath (Join-Path $dir $image))) { throw "Missing $image" }
}
Write-Output "$($result.Trim()) | $dir"
