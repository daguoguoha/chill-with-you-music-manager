param(
    [Parameter(Mandatory=$true)][string]$NewtonsoftJson,
    [Parameter(Mandatory=$true)][string]$QrCoder
)

$ErrorActionPreference = 'Stop'
$packages = Join-Path $PSScriptRoot '../../packages'
$stage = Join-Path ([IO.Path]::GetTempPath()) ('chill-library-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
Copy-Item -LiteralPath $NewtonsoftJson -Destination (Join-Path $stage 'Newtonsoft.Json.dll')
Copy-Item -LiteralPath $QrCoder -Destination (Join-Path $stage 'QRCoder.dll')
$exe = Join-Path $stage 'PlaylistLibraryTests.exe'
$refs = @('/r:System.Security.dll', '/r:netstandard.dll', ('/r:' + (Join-Path $stage 'Newtonsoft.Json.dll')), ('/r:' + (Join-Path $stage 'QRCoder.dll')))
$sources = @((Join-Path $PSScriptRoot 'PlaylistLibraryTests.cs'))
foreach ($platform in 'kugou', 'ximalaya') {
    $files = @('Bridge', 'Models', 'NetworkErrors')
    if ($platform -eq 'kugou') { $files += 'RequestIssue' }
    else { $files += @('NetworkRequestException', 'ListeningReport', 'ListeningHttp') }
    foreach ($file in $files) { $sources += Join-Path $packages "$platform/source/$file.cs" }
}
& "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo "/out:$exe" @refs @sources
if ($LASTEXITCODE -ne 0) { throw 'Playlist library tests did not compile.' }
& $exe
if ($LASTEXITCODE -ne 0) { throw 'Playlist library tests failed.' }
