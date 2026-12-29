# Pack the self-contained Release publish output. The SDK and vpk are build tools only.
[CmdletBinding()]
param(
    [ValidateSet('stable','rc')][string] $Channel = 'stable',
    [string] $Artifacts
)

$ErrorActionPreference = 'Stop'
if (!$Artifacts) {
    $Artifacts = if ($Channel -eq 'rc') { 'D:\Builds\Mica-for-Windows\rc2' } else { 'D:\Builds\Mica-for-Windows\app' }
}
$Artifacts = [IO.Path]::GetFullPath($Artifacts)
$id = 'YuukiAS.Mica'
$title = 'Mica for Windows'
$main = 'Mica.App'
$feed = 'win'
$publish = Join-Path $Artifacts 'publish\Mica.App\release_win-x64'
if ($Channel -eq 'rc') {
    $id = 'YuukiAS.Mica.RC'
    $title = 'Mica for Windows RC'
    $main = 'Mica.RC'
    $feed = 'rc'
    # Never relabel a stable publish or reuse a directory with stale binaries.
    $stage = Join-Path $Artifacts ("rc-" + [guid]::NewGuid().ToString('N'))
    $publish = Join-Path $stage 'publish-rc'
    dotnet publish "$PSScriptRoot\..\src\Mica.App\Mica.App.csproj" -c Release -r win-x64 --self-contained true `
        -m:1 --disable-build-servers -p:MicaChannel=rc -p:MicaSmoke=false "-p:ArtifactsPath=$stage" -o $publish
    if ($LASTEXITCODE) { throw 'RC publish failed.' }
}
if (!(Test-Path -LiteralPath (Join-Path $publish 'coreclr.dll')) -or
    !(Test-Path -LiteralPath (Join-Path $publish 'PresentationFramework.dll'))) {
    throw "Publish Mica.App with -r win-x64 --self-contained true before packing $publish."
}
$assembly = Get-Item -LiteralPath (Join-Path $publish "$main.dll")
$version = $assembly.VersionInfo.ProductVersion.Split('+')[0]
if ($assembly.VersionInfo.ProductName -ne $title -or
    ($Channel -eq 'rc' -and $version -ne '0.2.0-rc.1') -or
    !(Test-Path -LiteralPath (Join-Path $publish "$main.exe"))) {
    throw "Unexpected $Channel publish identity in $publish."
}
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
    'pack', '--packId', $id, '--channel', $feed, '--packVersion', $version,
    '--packTitle', $title, '--packAuthors', 'YuukiAS',
    '--packDir', $publish,  '--mainExe', "$main.exe",
    '--icon', (Join-Path $publish 'Mica.ico'), '--shortcuts', 'StartMenuRoot',
    '--runtime', 'win-x64', '--noPortable', '--outputDir', $output
)
& $vpk @arguments
if ($LASTEXITCODE -ne 0) { throw "Velopack failed ($LASTEXITCODE)." }
$setup = @(Get-ChildItem -LiteralPath $output -File -Filter "$id-*-Setup.exe")
if ($setup.Count -ne 1) { throw "Expected one Windows installer in $output." }
Get-FileHash -Algorithm SHA256 -LiteralPath $setup[0].FullName |
    ForEach-Object { "$($_.Hash)  $([IO.Path]::GetFileName($_.Path))" } |
    Set-Content -Encoding Ascii -LiteralPath "$($setup[0].FullName).sha256"
$setup[0].FullName
