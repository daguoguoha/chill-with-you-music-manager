param([Parameter(Mandatory=$true)][string]$GameDirectory)
$ErrorActionPreference='Stop'
$managed=Join-Path $GameDirectory 'Chill With You_Data\Managed'
$core=Join-Path $GameDirectory 'BepInEx\core'
$refs=@('mscorlib.dll','netstandard.dll','System.dll','System.Core.dll','UnityEngine.dll','UnityEngine.CoreModule.dll','UnityEngine.IMGUIModule.dll','UnityEngine.TextRenderingModule.dll') | ForEach-Object {Join-Path $managed $_}
$refs+=Join-Path $core 'BepInEx.dll'
$theme=Join-Path $PSScriptRoot '../netease/source/GameTheme.cs'
foreach($file in @($refs)+@($theme)){if(-not (Test-Path -LiteralPath $file -PathType Leaf)){throw ('Missing compiler input: '+$file)}}
$target=Join-Path $PSScriptRoot 'BepInEx\plugins\ChillMusicHub\ChillMusicHub.dll'
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$arguments=@('/nologo','/noconfig','/nostdlib','/target:library','/platform:x64',('/out:'+$target))+@($refs | ForEach-Object {'/reference:'+$_})+@($theme)+@(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'source') -Filter '*.cs' | Select-Object -ExpandProperty FullName)
& $compiler @arguments
if($LASTEXITCODE -ne 0){throw 'Music hub compilation failed.'}
