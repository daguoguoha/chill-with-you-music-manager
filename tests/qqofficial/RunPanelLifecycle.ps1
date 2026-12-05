<#
.SYNOPSIS
Checks the QQ panel across the first scene, long F9 holds and repeated presses.
.EXAMPLE
.\RunPanelLifecycle.ps1 -PlayerRoot 'D:\Fixtures\Chill with You'
.EXAMPLE
.\RunPanelLifecycle.ps1 -PlayerRoot 'D:\Fixtures\Chill with You' -Graphics
Follow the prompts in the isolated player window with the physical F9 key.
#>
param(
    [Parameter(Mandatory=$true)][string]$PlayerRoot,
    [string]$PluginPath,
    [switch]$Graphics,
    [ValidateRange(1, 600)][int]$StartupTimeoutSeconds = 40,
    [ValidateRange(1, 600)][int]$SceneTimeoutSeconds = 40,
    [ValidateRange(1, 600)][int]$InputTimeoutSeconds = 40,
    [ValidateRange(1, 600)][int]$ExitTimeoutSeconds = 10
)
$ErrorActionPreference = 'Stop'
if (-not $PluginPath) {
    $PluginPath = Join-Path $PSScriptRoot '../../packages/qqofficial/BepInEx/plugins/ChillQQOfficial/ChillQQOfficial.dll'
}
$dataName = 'Chill With You_Data'
$stage = Join-Path ([IO.Path]::GetTempPath()) ('qq-lifecycle-' + [Guid]::NewGuid().ToString('N'))
$stageData = Join-Path $stage $dataName
$managed = Join-Path $stageData 'Managed'
$core = Join-Path $stage 'BepInEx/core'
$plugins = Join-Path $stage 'BepInEx/plugins'
$utf8 = New-Object Text.UTF8Encoding($false)
$process = $null
$clock = [Diagnostics.Stopwatch]::StartNew()
$timeline = New-Object 'System.Collections.Generic.List[string]'
$phase = 'prepare'
$outcome = 'error'
$pluginHash = 'unavailable'
$mode = if ($Graphics) { 'physical-f9' } else { 'simulated-f9' }
$report = Join-Path (Split-Path -Parent $PSScriptRoot) ('failure-qq-panel-' + [Guid]::NewGuid().ToString('N'))

# Stage files are empty, monotonic and private to this run. A fast player may exit
# between polls; inspect the marker again after observing exit before declaring it missing.
function Wait-Marker([string]$name, [int]$seconds) {
    $script:phase = $name
    $timeline.Add("wait $name at $($clock.ElapsedMilliseconds) ms (budget ${seconds}s)")
    $path = Join-Path $stage "stage-$name"
    $deadline = $clock.ElapsedMilliseconds + 1000L * $seconds
    while (-not [IO.File]::Exists($path)) {
        if ($process.HasExited -or [IO.File]::Exists((Join-Path $stage 'stage-result-written'))) {
            if ([IO.File]::Exists($path)) { break }
            $script:outcome = 'early-result-or-exit'
            throw "Missing checkpoint: $name"
        }
        if ($clock.ElapsedMilliseconds -ge $deadline) {
            $script:outcome = 'timeout'
            throw "Timeout: $name"
        }
        [void]$process.WaitForExit(100)
    }
    $timeline.Add("seen $name at $($clock.ElapsedMilliseconds) ms")
}

function Stop-Player {
    if ($process -and -not $process.HasExited) {
        try { $process.Kill() } catch [InvalidOperationException] {
            if (-not $process.HasExited) { throw }
        }
        if (-not $process.WaitForExit(5000)) { throw 'Could not stop the isolated player.' }
    }
}

# Export fixed diagnostic tokens only. Log messages, paths, URLs, command lines and
# exception payloads may contain credentials even when they have no recognizable prefix.
function Save-FailureLog([string]$source, [string]$destination) {
    $writer = [IO.File]::CreateText($destination)
    try {
        if (-not [IO.File]::Exists($source)) { $writer.WriteLine('[missing]'); return }
        $number = 0
        $omitted = 0
        $markers = 'probe-awake|probe-ready|scene-loaded|input-ready|(?:cycle|hold-ready)-[1-4]|result-written'
        $checks = 'player-identity|startup-(?:plugin|host|panel)|wrong-key|input-adapter|(?:plugin|host|panel)-replaced|initial-state|focus-lost|poll-count|key-sample|visibility|short-hold|unexpected-exception'
        $frame = 'cycle=[1-4] down=[01] open=[01] held=[0-9]{1,7}'
        $signatures = @(
            'Preloader started|Preloader finished|Chainloader ready|Chainloader started|Chainloader startup complete'
            'Loading \[QQ panel lifecycle check|Loading \[QQ \u97f3\u4e50\u9009\u6b4c'
            'GfxDevice|Direct3D|NullGfxDevice|Fallback handler could not load library|Initialize engine version'
            'CS[0-9]{4}|HarmonyException|BadImageFormatException|ReflectionTypeLoadException|MissingFieldException'
            'FileLoadException|EntryPointNotFoundException|TargetInvocationException|DllNotFoundException'
            'FileNotFoundException|TypeLoadException|MissingMethodException|NullReferenceException'
            'InvalidOperationException|Exception|Fatal|Error|Warning|crash'
        ) -join '|'
        foreach ($line in [IO.File]::ReadLines($source)) {
            $number++
            $safe = $null
            switch ([IO.Path]::GetFileName($source)) {
                'frames.log' {
                    if ($line -cmatch "^($markers|$frame) frame=[0-9]{1,10}$") { $safe = $Matches[0] }
                }
                'lifecycle.txt' {
                    if ($line -cmatch "^(?:PASS (?:simulated-f9|physical-f9)|FAIL (?:$checks))$") { $safe = $Matches[0] }
                }
                default {
                    $tags = @([regex]::Matches($line, $signatures, 'IgnoreCase') | ForEach-Object { $_.Value.ToLowerInvariant() } | Select-Object -Unique)
                    if ($tags.Count) { $safe = $tags -join ', ' }
                }
            }
            if ($null -ne $safe) { $writer.WriteLine("${number}: $safe") } else { $omitted++ }
        }
        $writer.WriteLine("[lines=$number omitted=$omitted]")
    } catch {
        $writer.WriteLine('[incomplete read]')
    } finally { $writer.Dispose() }
}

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
    $phase = 'resolve-player'
    $player = (Resolve-Path -LiteralPath $PlayerRoot).Path
    $phase = 'resolve-plugin'
    $plugin = (Resolve-Path -LiteralPath $PluginPath).Path
    $phase = 'stage-player'
    $data = Join-Path $player $dataName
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
    $phase = 'compile-bootstrap'
    & $compiler /nologo /target:library "/out:$managed/Assembly-CSharp.dll" @unityRefs (Join-Path $PSScriptRoot 'PanelLifecycleBootstrap.cs') 2>&1 |
        Out-File -LiteralPath (Join-Path $stage 'compiler.log') -Encoding utf8
    if ($LASTEXITCODE) { throw 'Could not compile the isolated startup callback.' }
    $phase = 'isolate-player'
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
    $stagedPlugin = Join-Path $plugins 'ChillQQOfficial.dll'
    Copy-Item -LiteralPath $plugin -Destination $stagedPlugin
    $pluginHash = (Get-FileHash -LiteralPath $stagedPlugin -Algorithm SHA256).Hash

    $phase = 'compile-probe'
    & $compiler /nologo /target:library "/out:$plugins/PanelLifecycleProbe.dll" @unityRefs "/r:$managed/UnityEngine.IMGUIModule.dll" "/r:$core/BepInEx.dll" "/r:$core/0Harmony.dll" (Join-Path $PSScriptRoot 'PanelLifecycleProbe.cs') 2>&1 |
        Out-File -LiteralPath (Join-Path $stage 'compiler.log') -Encoding utf8 -Append
    if ($LASTEXITCODE) { throw 'Could not compile the QQ Unity lifecycle probe.' }

    $phase = 'launch'
    $launch = @{
        FilePath = Join-Path $stage 'Chill With You.exe'
        WorkingDirectory = $stage
        PassThru = $true
        ArgumentList = '-batchmode -nographics -noaudio -logFile player.log'
    }
    if ($Graphics) {
        [IO.File]::WriteAllText((Join-Path $stage 'physical-f9'), '')
        $launch.ArgumentList = '-screen-fullscreen 0 -screen-width 960 -screen-height 600 -noaudio -logFile player.log'
        Write-Host 'Focus the player window, start with F9 released, then follow its four F9 prompts.'
    } else { $launch.WindowStyle = 'Hidden' }
    $process = Start-Process @launch
    Wait-Marker 'probe-awake' $StartupTimeoutSeconds
    Wait-Marker 'probe-ready' $StartupTimeoutSeconds
    Wait-Marker 'scene-loaded' $SceneTimeoutSeconds
    Wait-Marker 'input-ready' $SceneTimeoutSeconds
    foreach ($n in 1..4) { Wait-Marker "cycle-$n" $InputTimeoutSeconds }
    Wait-Marker 'result-written' $ExitTimeoutSeconds
    $phase = 'player-exit'
    $timeline.Add("wait $phase at $($clock.ElapsedMilliseconds) ms (budget ${ExitTimeoutSeconds}s)")
    if (-not $process.WaitForExit(1000 * $ExitTimeoutSeconds)) {
        $outcome = 'timeout'
        throw 'Timeout waiting for player exit.'
    }
    $result = [IO.File]::ReadAllText((Join-Path $stage 'lifecycle.txt'))
    if ($process.ExitCode -ne 0 -or $result -cne "PASS $mode") {
        $outcome = 'invalid-result-or-exit'
        throw 'Invalid probe result or player exit code.'
    }
    $result
}
catch {
    $timeline.Add("$outcome at $($clock.ElapsedMilliseconds) ms")
    $exitState = 'not-started'
    if ($process) {
        $exitState = if ($process.HasExited) { "exit=$($process.ExitCode)" } else { 'running-at-failure' }
        try { Stop-Player } catch { $timeline.Add('isolated process could not be stopped before log capture') }
    }
    [void][IO.Directory]::CreateDirectory($report)
    [IO.File]::WriteAllLines((Join-Path $report 'summary.txt'),
        [string[]](@("mode=$mode", "dll-sha256=$pluginHash", "phase=$phase", "outcome=$outcome", $exitState) + $timeline.ToArray()), $utf8)
    foreach ($log in 'compiler.log','BepInEx/LogOutput.log','player.log','frames.log','lifecycle.txt') {
        Save-FailureLog (Join-Path $stage $log) (Join-Path $report ([IO.Path]::GetFileName($log)))
    }
    throw "QQ panel $mode failed at $phase ($outcome). Diagnostics: $report"
}
finally {
    if ($process) { Stop-Player; $process.Dispose() }
    if (Test-Path -LiteralPath $stage -PathType Container) {
        $target = (Resolve-Path -LiteralPath $stage).Path
        if ($target -ne $stage -or
            [IO.Path]::GetFileName($target) -notmatch '^qq-lifecycle-[0-9a-f]{32}$') { throw 'Unexpected test directory.' }
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
