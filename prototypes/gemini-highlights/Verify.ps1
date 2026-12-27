[CmdletBinding()]
param(
    [string] $Artifacts = $(if ($env:MICA_OUT) { $env:MICA_OUT } else { Join-Path $PSScriptRoot 'artifacts' }),
    [string] $Output = (Join-Path $Artifacts ('probe-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff')))
)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Artifacts 'bin\Reader\release\Mica.Reader.exe'
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$process = Start-Process -FilePath $exe -ArgumentList "--verify `"$dir`"" -WindowStyle Hidden -PassThru
if (!$process.WaitForExit(90000)) { throw "Timed out, inspect own test PID $($process.Id)." }
$result = Get-Content -LiteralPath (Join-Path $dir 'result.txt') -Raw -Encoding UTF8
if ($process.ExitCode -ne 0 -or $result -notlike 'PASS *') {
    throw "WPF exit $($process.ExitCode) $result"
}
foreach ($file in 'reading.pdf','reading.md','marked.png','wrapped.png','stale.png','page-1.png','unmarked.pdf','long.pdf','partial.md','partial.pdf','partial.png','unicode.pdf','alternate.md') {
    if (!(Test-Path -LiteralPath (Join-Path $dir $file))) { throw "Missing $file" }
}
Write-Output "$($result.Trim()) | $dir"
