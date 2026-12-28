# Pack the self-contained Release publish output. The SDK and vpk are build tools only.
[CmdletBinding()]
param(
    [string] $Artifacts = 'D:\Builds\Mica-for-Windows\app'
)

$ErrorActionPreference = 'Stop'
$publish = Join-Path $Artifacts 'publish\Mica.App\release_win-x64'
if (!(Test-Path -LiteralPath (Join-Path $publish 'coreclr.dll')) -or
    !(Test-Path -LiteralPath (Join-Path $publish 'PresentationFramework.dll'))) {
    throw "Publish Mica.App with -r win-x64 --self-contained true before packing $publish."
}
$assembly = Get-Item -LiteralPath (Join-Path $publish 'Mica.App.dll')
$version = $assembly.VersionInfo.ProductVersion.Split('+')[0]
$cliVersion = '1.2.161'
$toolDir = Join-Path $Artifacts "tools\vpk-$cliVersion"
$vpk = Join-Path $toolDir 'vpk.exe'
if (!(Test-Path -LiteralPath $vpk)) {
    dotnet tool install vpk --version $cliVersion --tool-path $toolDir
    if ($LASTEXITCODE -ne 0) { throw 'Could not install the local Velopack CLI.' }
}

# Build into a fresh directory so a local rebuild cannot include older releases.
$output = Join-Path $Artifacts "releases\$version-$(Get-Date -Format 'yyyyMMdd-HHmmssfff')"
$arguments = @(
    'pack', '--packId', 'YuukiAS.Mica', '--packVersion', $version,
    '--packTitle', 'Mica for Windows', '--packAuthors', 'YuukiAS',
    '--packDir', $publish, '--mainExe', 'Mica.App.exe',
    '--icon', (Join-Path $publish 'Mica.ico'), '--shortcuts', 'StartMenuRoot',
    '--runtime', 'win-x64', '--noPortable', '--outputDir', $output
)
& $vpk @arguments
if ($LASTEXITCODE -ne 0) { throw "Velopack failed ($LASTEXITCODE)." }
$setup = @(Get-ChildItem -LiteralPath $output -File -Filter 'YuukiAS.Mica*-Setup.exe')
if ($setup.Count -ne 1) { throw "Expected one Windows installer in $output." }
$setup[0].FullName
