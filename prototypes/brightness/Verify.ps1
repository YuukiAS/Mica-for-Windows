[CmdletBinding()]
param(
    [string] $Artifacts = $(if ($env:MICA_OUT) { $env:MICA_OUT } else { Join-Path $PSScriptRoot 'artifacts' }),
    [string] $Output = (Join-Path $Artifacts ('probe-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))),
    [ValidateSet('Wpf', 'WinUI', 'Both')] [string] $Framework = 'Both'
)

$ErrorActionPreference = 'Stop'
$targets = if ($Framework -eq 'Both') { 'Wpf', 'WinUI' } else { $Framework }
$failures = @()
foreach ($target in $targets) {
    $exe = Join-Path $Artifacts "bin\Mica.$target\release_win-x64\Mica.$target.exe"
    $dir = (New-Item -ItemType Directory -Path (Join-Path $Output $target)).FullName
    $process = Start-Process -FilePath $exe -ArgumentList "--verify `"$dir`"" -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(30000)) {
        $failures += "$target timed out. Inspect test PID $($process.Id)"
        continue
    }
    $report = Join-Path $dir 'result.txt'
    $result = if (Test-Path -LiteralPath $report) { Get-Content -LiteralPath $report -Raw }
    if ($process.ExitCode -ne 0 -or $result -notlike 'PASS *' -or !(Test-Path -LiteralPath (Join-Path $dir 'panel.png'))) {
        $failures += "$target exit $($process.ExitCode) $result"
        continue
    }
    Write-Output "$target $($result.Trim()) | $dir"
}
if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
