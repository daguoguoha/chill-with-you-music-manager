param([Parameter(Mandatory=$true)][string]$NewtonsoftJson)

$ErrorActionPreference = 'Stop'
$stage = Join-Path ([IO.Path]::GetTempPath()) ('ChillQQOfficialTests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$json = Join-Path $stage 'Newtonsoft.Json.dll'
$executable = Join-Path $stage 'QqOfficialLibraryTests.exe'
try {
    Copy-Item -LiteralPath $NewtonsoftJson -Destination $json
    $source = Join-Path $PSScriptRoot '../../packages/qqofficial/source/QqOfficialLibrary.cs'
    $publicSource = Join-Path $PSScriptRoot '../../packages/qqofficial/source/PublicLibrary.cs'
    $diagnostics = Join-Path $PSScriptRoot '../../packages/qqofficial/source/PlaylistDiagnostics.cs'
    $checks = Join-Path $PSScriptRoot 'QqOfficialLibraryTests.cs'
    $publicChecks = Join-Path $PSScriptRoot 'PublicLibraryTests.cs'
    $transportChecks = Join-Path $PSScriptRoot 'PlaylistTransportTests.cs'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $compiler /nologo /target:exe "/r:$json" "/out:$executable" $source $publicSource $diagnostics $checks $publicChecks $transportChecks
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the official QQ Music playlist checks.' }
    & $executable
    if ($LASTEXITCODE -ne 0) { throw 'Official QQ Music playlist checks failed.' }
}
finally {
    foreach ($file in $json, $executable) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    [IO.Directory]::Delete($stage)
}
