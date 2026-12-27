[CmdletBinding()]
param(
    [string] $Artifacts = $(if ($env:MICA_OUT) { $env:MICA_OUT } else { Join-Path $PSScriptRoot 'artifacts' }),
    [string] $Output = (Join-Path $Artifacts ('probe-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff')))
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Artifacts 'bin\Transfer\release\Mica.Transfer.exe'
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$oldTemp, $oldTmp = $env:TEMP, $env:TMP
try {
    $env:TEMP = $env:TMP = $dir
    $process = Start-Process -FilePath $exe -ArgumentList "--verify `"$dir`"" -WindowStyle Hidden -PassThru
} finally {
    $env:TEMP, $env:TMP = $oldTemp, $oldTmp
}
if (!$process.WaitForExit(60000)) { throw "Timed out, inspect own test PID $($process.Id)." }
$result = Get-Content -LiteralPath (Join-Path $dir 'result.txt') -Raw -Encoding UTF8
if ($process.ExitCode -ne 0 -or $result -notlike 'PASS *') {
    throw "WPF exit $($process.ExitCode) $result"
}
foreach ($file in 'review.png','progress.png','received.png') {
    if (!(Test-Path -LiteralPath (Join-Path $dir $file))) { throw "Missing $file" }
}
Write-Output "$($result.Trim()) | $dir"
