<#
.SYNOPSIS
Runs the production QQ panel across the Unity player's first scene and F9 press/release frames.
.EXAMPLE
.\RunPanelLifecycle.ps1 -PlayerRoot 'D:\Fixtures\Chill with You'
PlayerRoot supplies a Windows Mono player with BepInEx 5. Its player binaries are read-only inputs.
#>
param(
    [Parameter(Mandatory=$true)][string]$PlayerRoot,
    [string]$PluginPath
)
$ErrorActionPreference = 'Stop'
if (-not $PluginPath) {
    $PluginPath = Join-Path $PSScriptRoot '../../packages/qqofficial/BepInEx/plugins/ChillQQOfficial/ChillQQOfficial.dll'
}
$player = (Resolve-Path -LiteralPath $PlayerRoot).Path
$plugin = (Resolve-Path -LiteralPath $PluginPath).Path
$dataName = 'Chill With You_Data'
$data = Join-Path $player $dataName
$stage = Join-Path $PSScriptRoot ('qq-lifecycle-' + [Guid]::NewGuid().ToString('N'))
$stageData = Join-Path $stage $dataName
$managed = Join-Path $stageData 'Managed'
$core = Join-Path $stage 'BepInEx/core'
$plugins = Join-Path $stage 'BepInEx/plugins'
$utf8 = New-Object Text.UTF8Encoding($false)
$process = $null

function IdentityBytes([string[]]$names) {
    $buffer = New-Object IO.MemoryStream
    $writer = New-Object IO.BinaryWriter($buffer)
    try {
        foreach ($name in $names) {
            $bytes = [Text.Encoding]::UTF8.GetBytes($name)
            $writer.Write([int]$bytes.Length)
            $writer.Write($bytes)
            while ($buffer.Position % 4) { $writer.Write([byte]0) }
        }
        return ,$buffer.ToArray()
    } finally { $writer.Dispose(); $buffer.Dispose() }
}

try {
    foreach ($dir in $managed,$core,$plugins) { [void][IO.Directory]::CreateDirectory($dir) }
    foreach ($file in 'Chill With You.exe','UnityPlayer.dll','winhttp.dll') {
        Copy-Item -LiteralPath (Join-Path $player $file) -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $player 'MonoBleedingEdge') -Destination $stage -Recurse
    Get-ChildItem -LiteralPath (Join-Path $player 'BepInEx/core') -Filter '*.dll' -File |
        Copy-Item -Destination $core
    [IO.File]::WriteAllText((Join-Path $stage 'doorstop_config.ini'),
        "[General]
enabled=true
target_assembly=BepInEx\core\BepInEx.Preloader.dll
", $utf8)

    # Include only the engine, .NET and the JSON dependency. No gameplay code, service SDKs,
    # Steam native libraries, user plugins, account data, saves, or image fixtures are staged.
    Get-ChildItem -LiteralPath (Join-Path $data 'Managed') -Filter '*.dll' -File |
        Where-Object { $_.Name -match '^(?:UnityEngine(?:\..*)?|System(?:\..*)?|Mono(?:\..*)?|I18N(?:\..*)?|Microsoft\.CSharp|mscorlib|netstandard|Newtonsoft\.Json)\.dll$' } |
        Copy-Item -Destination $managed
    foreach ($file in 'boot.config','globalgamemanagers.assets','globalgamemanagers.assets.resS','level0','sharedassets0.assets','sharedassets0.assets.resS') {
        Copy-Item -LiteralPath (Join-Path $data $file) -Destination $stageData
    }
    Copy-Item -LiteralPath (Join-Path $data 'Resources') -Destination $stageData -Recurse
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    $unityRefs = @("$managed/netstandard.dll", "$managed/UnityEngine.dll", "$managed/UnityEngine.CoreModule.dll") |
        ForEach-Object { "/r:$_" }
    & $compiler /nologo /target:library "/out:$managed/Assembly-CSharp.dll" @unityRefs (Join-Path $PSScriptRoot 'PanelLifecycleBootstrap.cs')
    if ($LASTEXITCODE) { throw 'Could not compile the isolated startup callback.' }
    $assemblies = Get-Content -LiteralPath (Join-Path $data 'ScriptingAssemblies.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $keep = @(for ($i = 0; $i -lt $assemblies.names.Count; $i++) {
        if (Test-Path -LiteralPath (Join-Path $managed $assemblies.names[$i]) -PathType Leaf) { $i }
    })
    $catalog = @{ names = @($keep | ForEach-Object { $assemblies.names[$_] }); types = @($keep | ForEach-Object { $assemblies.types[$_] }) }
    [IO.File]::WriteAllText((Join-Path $stageData 'ScriptingAssemblies.json'), ($catalog | ConvertTo-Json -Compress), $utf8)
    $callback = '{"root":[{"assemblyName":"Assembly-CSharp","nameSpace":"","className":"PanelLifecycleBootstrap","methodName":"Initialize","loadTypes":4,"isUnityClass":false}]}'
    [IO.File]::WriteAllText((Join-Path $stageData 'RuntimeInitializeOnLoads.json'), $callback, $utf8)

    # Give the copy its own Unity identity before it can run. Preserve serialized string lengths
    # and object offsets, and require exactly one adjacent PlayerSettings identity to match.
    $original = @(Get-Content -LiteralPath (Join-Path $data 'app.info') -Encoding UTF8 | Where-Object { $_ })
    if ($original.Count -ne 2) { throw 'Unsupported Unity app.info identity.' }
    $testNames = @('CmmUnit'.PadRight($utf8.GetByteCount($original[0]), '_'), 'QQPanelTest'.PadRight($utf8.GetByteCount($original[1]), '_'))
    $needle = IdentityBytes $original
    $replacement = IdentityBytes $testNames
    if ($needle.Length -ne $replacement.Length) { throw 'Unsupported Unity PlayerSettings string lengths.' }
    $global = [IO.File]::ReadAllBytes((Join-Path $data 'globalgamemanagers'))
    $latin = [Text.Encoding]::GetEncoding(28591)
    $raw = $latin.GetString($global)
    $find = $latin.GetString($needle)
    $offset = $raw.IndexOf($find, [StringComparison]::Ordinal)
    if ($offset -lt 0 -or $raw.IndexOf($find, $offset + 1, [StringComparison]::Ordinal) -ge 0) {
        throw 'Could not isolate the Unity player identity.'
    }
    [Buffer]::BlockCopy($replacement, 0, $global, $offset, $replacement.Length)
    [IO.File]::WriteAllBytes((Join-Path $stageData 'globalgamemanagers'), $global)
    [IO.File]::WriteAllLines((Join-Path $stageData 'app.info'), $testNames, $utf8)
    Copy-Item -LiteralPath $plugin -Destination (Join-Path $plugins 'ChillQQOfficial.dll')

    & $compiler /nologo /target:library "/out:$plugins/PanelLifecycleProbe.dll" @unityRefs "/r:$core/BepInEx.dll" "/r:$core/0Harmony.dll" (Join-Path $PSScriptRoot 'PanelLifecycleProbe.cs')
    if ($LASTEXITCODE) { throw 'Could not compile the QQ Unity lifecycle probe.' }

    $process = Start-Process -FilePath (Join-Path $stage 'Chill With You.exe') -WorkingDirectory $stage -WindowStyle Hidden -PassThru -ArgumentList '-batchmode -nographics -noaudio -logFile player.log'
    if (-not $process.WaitForExit(40000)) { throw 'Timed out waiting for the first Unity scene and F9 frames.' }
    if (-not (Test-Path -LiteralPath (Join-Path $stage 'lifecycle.txt'))) { throw "Unity did not produce a result (exit $($process.ExitCode))." }
    $result = Get-Content -LiteralPath (Join-Path $stage 'lifecycle.txt') -Raw -Encoding UTF8
    if ($process.ExitCode -ne 0 -or -not $result.StartsWith('PASS ')) { throw $result }
    $result
}
catch {
    foreach ($log in 'BepInEx/LogOutput.log','player.log','frames.log','lifecycle.txt') {
        $path = Join-Path $stage $log
        if (Test-Path -LiteralPath $path) { Get-Content -LiteralPath $path -Tail 12 | Out-Host }
    }
    throw
}
finally {
    if ($process) {
        if (-not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
    if (Test-Path -LiteralPath $stage -PathType Container) {
        $target = (Resolve-Path -LiteralPath $stage).Path
        if ([IO.Path]::GetDirectoryName($target) -ne (Resolve-Path -LiteralPath $PSScriptRoot).Path -or
            [IO.Path]::GetFileName($target) -notmatch '^qq-lifecycle-[0-9a-f]{32}$') { throw 'Unexpected test directory.' }
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
