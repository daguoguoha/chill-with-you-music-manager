param([string]$Package=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
$testFolder=Join-Path ([IO.Path]::GetTempPath()) ('ChillSuite-'+[guid]::NewGuid().ToString('N'))
$fixture=Join-Path $testFolder 'package'
$game=Join-Path $testFolder 'steamapps\common\game'
$engine=Join-Path $fixture 'Manager.ps1'
$ps=Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'

function Write-Text([string]$Path,[string]$Text) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllText($Path,$Text,[Text.UTF8Encoding]::new($true))
}
function Run([string]$Action,[string]$Id) {
    $childArgs=@('-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',$engine,'-Action',$Action,'-GameDirectory',$game)
    if ($Id) {$childArgs+=@('-Id',$Id)}
    return ((& $ps @childArgs) | ConvertFrom-Json)
}
function Require($Result,[string]$Reason) { if (-not $Result) {throw $Reason} }

# Each tiny provider uses the same per-module install and undo path as the product.
$installer=@'
param([switch]$Headless,[string]$GameDirectory)
$ErrorActionPreference='Stop'
$id=(Get-Item -LiteralPath $PSScriptRoot).Name
if(Test-Path -LiteralPath (Join-Path $GameDirectory ('fail-'+$id))) {exit 21}
$relative='BepInEx\plugins\'+$id+'\'+$id+'.dll'
$to=Join-Path $GameDirectory $relative
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot $relative) -Destination $to -Force
[IO.File]::WriteAllText((Join-Path $GameDirectory ($id+'.json')),'{"Version":"1.0.0"}')
'@
try {
    [void][IO.Directory]::CreateDirectory($fixture)
    Copy-Item -LiteralPath (Join-Path $Package 'Manager.ps1') -Destination $engine
    [void][IO.Directory]::CreateDirectory((Join-Path $game 'Chill With You_Data\Managed'))
    Write-Text (Join-Path $game 'Chill With You.exe') 'game fixture'
    Write-Text (Join-Path $testFolder 'steamapps\appmanifest_3548580.acf') '"AppState" { "installdir" "game" "buildid" "123" }'
    Write-Text (Join-Path $fixture 'BUILDINFO.json') '{"GameSteamBuildID":"122"}'
    $entries=foreach ($id in @('hub','netease','qqofficial','kugou','bilibili','ximalaya','saltplayer','speed','progress')) {
        $dir=Join-Path $fixture $id
        $primary='BepInEx\plugins\'+$id+'\'+$id+'.dll'
        Write-Text (Join-Path $dir $primary) ('payload '+$id)
        Write-Text (Join-Path $dir 'Install.ps1') $installer
        $target=@{Path=$primary;Hash=(Get-FileHash (Join-Path $dir $primary)).Hash}
        @{Id=$id;Name=$id;Version='1.0.0';Folder=$id;Primary=$primary;Manifest=($id+'.json');Hint='';Hotkey='F4';Targets=@($target);Files=@($target,@{Path='Install.ps1';Hash=(Get-FileHash (Join-Path $dir 'Install.ps1')).Hash})}
    }
    Write-Text (Join-Path $fixture 'catalog.json') (@{Plugins=@($entries);CoreFiles=@();LoaderFiles=@()} | ConvertTo-Json -Depth 8)
    $state=Run Status
    Require (($state.Diagnostics.Messages -join '') -match 'Build 123.+122') 'A game update was not identified'
    Require ((Run Install 'netease').Ok) 'fixture install'
    Require ((Run Disable 'netease').Ok) 'fixture disable'
    $last=Join-Path $game '.chill-music-manager\netease\last.json'
    $before=(Get-Content $last -Raw -Encoding UTF8 | ConvertFrom-Json).Token
    Write-Text (Join-Path $game 'fail-bilibili') ''
    Require (-not (Run InstallSuite).Ok) 'Simulated partial failure passed'
    Require ((Test-Path (Join-Path $game 'BepInEx\plugins\netease\netease.dll.disabled')) -and -not (Test-Path (Join-Path $game 'qqofficial.json'))) 'Partial installation was not rolled back'
    Require ((Get-Content $last -Raw -Encoding UTF8 | ConvertFrom-Json).Token -eq $before) 'Prior undo pointer was lost'
    [IO.File]::Delete((Join-Path $game 'fail-bilibili'))
    $result=Run InstallSuite
    Require $result.Ok $result.Message
    $state=Run Status
    Require (@($state.Plugins|Where-Object {$_.Enabled -and -not $_.NeedsRepair}).Count -eq 8) 'Suite did not enable its eight members'
    Require (-not (Test-Path (Join-Path $game 'progress.json'))) 'Optional progress module changed'
    $after=(Get-Content $last -Raw -Encoding UTF8 | ConvertFrom-Json).Token
    Require ((Run InstallSuite).Ok) 'Repeat installation failed'
    Require ((Get-Content $last -Raw -Encoding UTF8 | ConvertFrom-Json).Token -eq $after) 'A no-op reset the undo pointer'
    Require ((Run Undo 'netease').Ok) 'Per-module undo failed after suite install'
    Require (Test-Path (Join-Path $game 'BepInEx\plugins\netease\netease.dll.disabled')) 'Undo did not restore disabled state'
    Write-Output 'PASS integrated install, retry, update detection, partial rollback, previous undo, optional module and individual undo'
} finally {
    if ((Split-Path -Parent $testFolder) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        (Split-Path -Leaf $testFolder) -match '^ChillSuite-[0-9a-f]{32}$' -and [IO.Directory]::Exists($testFolder)) {
        Remove-Item -LiteralPath $testFolder -Recurse -Force
    }
}
