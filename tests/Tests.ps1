param([string]$Package=(Split-Path -Parent $PSScriptRoot),[string]$PreviousPackage)
$ErrorActionPreference='Stop'
$Package=[IO.Path]::GetFullPath($Package)
$sandbox=Join-Path (Split-Path -Parent $Package) ('mt-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $sandbox -Force | Out-Null
$shell=Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
$catalog=Get-Content -LiteralPath (Join-Path $Package 'catalog.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$results=New-Object 'Collections.Generic.List[object]'
function Assert($Condition,[string]$Message) {if(-not $Condition){throw $Message}}
function Call([string]$Action,[string]$Game,[string]$Id,[string]$At=$Package) {
    $argsList=@('-NoLogo','-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',(Join-Path $At 'Manager.ps1'),'-Action',$Action)
    if($Game) {$argsList+=@('-GameDirectory',$Game)}
    if($Id) {$argsList+=@('-Id',$Id)}
    $raw=& $shell @argsList
    try {return ($raw | ConvertFrom-Json)}catch {throw ('无效 JSON：'+($raw -join "`n"))}
}
function Game([string]$Name) {
    $path=Join-Path $sandbox $Name
    New-Item -ItemType Directory -Path (Join-Path $path 'Chill With You_Data\Managed') -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $path 'Chill With You.exe'),'fixture, not a game')
    return $path
}
function Hash([string]$Path) {return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash}
function Test([string]$Name,[scriptblock]$Body) {
    $watch=[Diagnostics.Stopwatch]::StartNew()
    try {& $Body;$results.Add([pscustomobject]@{Name=$Name;Passed=$true;Seconds=[math]::Round($watch.Elapsed.TotalSeconds,2)});Write-Output ('PASS '+$Name)}
    catch {$results.Add([pscustomobject]@{Name=$Name;Passed=$false;Error=$_.Exception.Message});Write-Output ('FAIL '+$Name+' '+$_.Exception.Message);throw}
}
try {
    Test '无需游戏即可校验全部随包模块' {
        $status=Call Status '' ''
        Assert ($status.Ok -and $status.Plugins.Count -eq $catalog.Plugins.Count) '插件数量不正确'
        foreach($p in $catalog.Plugins){$r=Call Verify '' $p.Id;Assert $r.Ok $r.Message}
    }
    $game=Game '五平台共存 中文路径'
    Test '全部模块全新安装共存及完整文件校验' {
        foreach($p in $catalog.Plugins){
            $r=Call Install $game $p.Id;Assert $r.Ok $r.Message
            foreach($t in $p.Targets){Assert ((Hash (Join-Path $game $t.Path)) -eq $t.Hash) ('文件错误 '+$t.Path)}
            $record=Get-Content -LiteralPath (Join-Path $game $p.Manifest) -Raw -Encoding UTF8 | ConvertFrom-Json
            Assert ($record.Version -eq $p.Version) ('安装记录版本错误 '+$p.Id)
        }
        $status=Call Status $game '';Assert ($status.Diagnostics.Blockers.Count -eq 0) ($status.Diagnostics.Blockers -join ';')
        Assert (@($status.Plugins | Where-Object {$_.Enabled -and -not $_.NeedsRepair}).Count -eq $catalog.Plugins.Count) '共存状态错误'
    }
    $sentinel=Join-Path $game 'BepInEx\plugins\ChillBilibiliPlaylist\account\fixture.txt'
    New-Item -ItemType Directory -Path (Split-Path -Parent $sentinel) -Force | Out-Null
    [IO.File]::WriteAllText($sentinel,'test sentinel only, no credentials')
    $sentinelHash=Hash $sentinel
    Test '全部模块停用、启用、撤回及账号标记保留' {
        foreach($p in $catalog.Plugins) {
            $r=Call Disable $game $p.Id;Assert $r.Ok $r.Message
            Assert (-not(Test-Path -LiteralPath (Join-Path $game $p.Primary))) '停用失败'
            $r=Call Enable $game $p.Id;Assert $r.Ok $r.Message
            $r=Call Undo $game $p.Id;Assert $r.Ok $r.Message
            Assert (Test-Path -LiteralPath (Join-Path $game ($p.Primary+'.disabled'))) '撤回启用失败'
            $r=Call Enable $game $p.Id;Assert $r.Ok $r.Message
        }
        Assert ((Hash $sentinel) -eq $sentinelHash) '账号标记被更改'
    }
    $bilibili=@($catalog.Plugins | Where-Object Id -eq bilibili)[0]
    Test '进度插件更新、停用、启用与撤回保留记录和配置' {
        $record=Join-Path $game 'BepInEx\config\ChillAudioProgress\progress.json'
        $config=Join-Path $game 'BepInEx\config\local.chill.audioprogress.cfg'
        New-Item -ItemType Directory -Path (Split-Path -Parent $record) -Force | Out-Null
        [IO.File]::WriteAllText($record,'{"Schema":1,"Tracks":{"ximalaya:fixture":{"Seconds":123,"Duration":3600,"UpdatedUtc":1}}}')
        [IO.File]::WriteAllText($config,"[Progress]`nEnabled = true`nResumeOnPlay = false")
        $saved=Hash $record;$settings=Hash $config
        foreach($action in @('Install','Undo','Disable','Enable','Undo','Enable')) {
            $r=Call $action $game progress;Assert $r.Ok $r.Message
            Assert ((Hash $record) -eq $saved -and (Hash $config) -eq $settings) ('进度数据被修改 '+$action)
        }
    }
    Test '进度插件可独立首次安装并撤回' {
        $fresh=Game '独立进度插件'
        $r=Call Install $fresh progress;Assert $r.Ok $r.Message
        $progress=@($catalog.Plugins | Where-Object Id -eq progress)[0]
        Assert ((Hash (Join-Path $fresh $progress.Primary)) -eq $progress.Targets[0].Hash) '进度插件安装失败'
        Assert (-not(Test-Path -LiteralPath (Join-Path $fresh 'BepInEx\plugins\ChillBilibiliPlaylist'))) '独立安装部署了其他平台'
        $r=Call Undo $fresh progress;Assert $r.Ok $r.Message
        Assert (-not(Test-Path -LiteralPath (Join-Path $fresh $progress.Primary))) '进度插件初装撤回失败'
        Assert (Test-Path -LiteralPath (Join-Path $fresh 'BepInEx\core\BepInEx.dll')) '共享框架被删除'
    }
    Test '重复安装可撤回且保留既有文件' {
        $before=Hash (Join-Path $game $bilibili.Primary)
        $r=Call Install $game bilibili;Assert $r.Ok $r.Message
        $r=Call Undo $game bilibili;Assert $r.Ok $r.Message
        Assert ((Hash (Join-Path $game $bilibili.Primary)) -eq $before) '重复安装撤回损坏文件'
        Assert ((Hash $sentinel) -eq $sentinelHash) '账号标记被更改'
    }
    Test '停用状态安装后可撤回到停用状态' {
        $r=Call Disable $game bilibili;Assert $r.Ok $r.Message
        $r=Call Install $game bilibili;Assert $r.Ok $r.Message
        Assert (-not(Test-Path -LiteralPath (Join-Path $game ($bilibili.Primary+'.disabled')))) '遗留停用文件'
        $r=Call Undo $game bilibili;Assert $r.Ok $r.Message
        Assert (-not(Test-Path -LiteralPath (Join-Path $game $bilibili.Primary))) '未撤回到停用状态'
        Assert (Test-Path -LiteralPath (Join-Path $game ($bilibili.Primary+'.disabled'))) '停用文件未恢复'
        $r=Call Enable $game bilibili;Assert $r.Ok $r.Message
    }
    Test '拒绝覆盖操作后手动更改的文件' {
        $r=Call Disable $game bilibili;Assert $r.Ok $r.Message
        $inactive=Join-Path $game ($bilibili.Primary+'.disabled')
        [IO.File]::AppendAllText($inactive,'manual modification')
        $before=Hash $inactive
        $r=Call Undo $game bilibili;Assert (-not $r.Ok) '误覆盖手动改动'
        Assert ((Hash $inactive) -eq $before) '失败撤回改动了文件'
        $r=Call Install $game bilibili;Assert $r.Ok $r.Message
    }
    Test '修复缺少依赖且可撤回修复' {
        $dependency=Join-Path $game 'BepInEx\plugins\ChillBilibiliPlaylist\NAudio.Core.dll'
        $old=Join-Path $sandbox 'removed-for-test.dll';Move-Item -LiteralPath $dependency -Destination $old
        $status=Call Status $game '';Assert (@($status.Plugins | Where-Object Id -eq bilibili)[0].NeedsRepair) '未识别缺少依赖'
        $r=Call Install $game bilibili;Assert $r.Ok $r.Message;Assert (Test-Path -LiteralPath $dependency) '修复没有恢复依赖'
        $r=Call Undo $game bilibili;Assert $r.Ok $r.Message;Assert (-not(Test-Path -LiteralPath $dependency)) '撤回修复没有恢复原状态'
        $r=Call Install $game bilibili;Assert $r.Ok $r.Message
    }
    Test '完整 ChillPatcher 冲突时阻止安装但允许停用' {
        $conflict=Join-Path $game 'BepInEx\plugins\other\ChillPatcher.dll';New-Item -ItemType Directory -Path (Split-Path -Parent $conflict) -Force | Out-Null
        [IO.File]::WriteAllText($conflict,'fixture')
        $r=Call Install $game bilibili;Assert (-not $r.Ok) '未拦截完整插件冲突'
        $r=Call Disable $game bilibili;Assert $r.Ok $r.Message
        Move-Item -LiteralPath $conflict -Destination (Join-Path $sandbox 'conflict.disabled')
        $r=Call Enable $game bilibili;Assert $r.Ok $r.Message
    }
    Test '旧 QQ 插件的 F9 冲突仅影响 QQ 官方页，保留旧文件并支持停用和撤回' {
        $qq=@($catalog.Plugins | Where-Object Id -eq qqofficial)[0]
        $legacy=Join-Path $game 'BepInEx\plugins\other\ChillQQMusicPlaylist.dll'
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $legacy))
        [IO.File]::WriteAllText($legacy,'test marker')
        $status=Call Status $game ''
        Assert (@($status.Plugins | Where-Object {$_.Id -eq 'qqofficial' -and $_.Conflict}).Count -eq 1) '未提示新旧 F9 冲突'
        Assert (-not @($status.Plugins | Where-Object {$_.Id -ne 'qqofficial' -and $_.Conflict}).Count) '错误阻止其他平台'
        $r=Call Install $game qqofficial;Assert (-not $r.Ok) '未拦截新旧同时启用'
        $r=Call Disable $game qqofficial;Assert $r.Ok $r.Message
        $r=Call Enable $game qqofficial;Assert (-not $r.Ok) '未拦截重新启用'
        $r=Call Undo $game qqofficial;Assert (-not $r.Ok) '撤回启用了冲突的插件'
        $r=Call Install $game speed;Assert $r.Ok $r.Message
        Assert ([IO.File]::ReadAllText($legacy) -ceq 'test marker') '修改了旧插件'
        Move-Item -LiteralPath $legacy -Destination ($legacy+'.disabled')
        $r=Call Undo $game qqofficial;Assert $r.Ok $r.Message
        Assert (Test-Path -LiteralPath (Join-Path $game $qq.Primary)) '未恢复官方页模块'
    }
    Test '非标准目录重复 DLL 检测' {
        $duplicate=Join-Path $game 'BepInEx\plugins\other\ChillBilibiliPlaylist.dll'
        Copy-Item -LiteralPath (Join-Path $game $bilibili.Primary) -Destination $duplicate
        $r=Call Install $game bilibili;Assert (-not $r.Ok) '未拦截重复 DLL'
        Move-Item -LiteralPath $duplicate -Destination (Join-Path $sandbox 'duplicate.disabled')
    }
    Test '拒绝降级新版本' {
        $manifest=Join-Path $game $bilibili.Manifest;$original=[IO.File]::ReadAllText($manifest)
        $record=$original | ConvertFrom-Json;$record.Version='99.0.0';$record | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $manifest -Encoding UTF8
        $r=Call Install $game bilibili;Assert (-not $r.Ok) '发生降级'
        [IO.File]::WriteAllText($manifest,$original,(New-Object Text.UTF8Encoding($true)))
    }
    Test '并发操作锁' {
        $lock=[IO.File]::Open((Join-Path $game '.chill-music-manager.lock'),[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
        try {$r=Call Disable $game bilibili;Assert (-not $r.Ok) '未阻止并发修改'}finally {$lock.Dispose()}
    }
    Test '拒绝不同加载器及缺失共享框架文件' {
        $loader=Join-Path $game 'winhttp.dll';$original=[IO.File]::ReadAllBytes($loader);[IO.File]::AppendAllText($loader,'changed')
        try {$r=Call Install $game bilibili;Assert (-not $r.Ok) '未拦截不同加载器'}finally {[IO.File]::WriteAllBytes($loader,$original)}
        $core=Join-Path $game 'BepInEx\core\0Harmony.dll';$moved=Join-Path $sandbox '0Harmony.dll';Move-Item -LiteralPath $core -Destination $moved
        try {$r=Call Install $game bilibili;Assert (-not $r.Ok) '未拦截缺失共享依赖'}finally {Move-Item -LiteralPath $moved -Destination $core}
    }
    Test '损坏备份在撤回前被识别' {
        $r=Call Disable $game bilibili;Assert $r.Ok $r.Message
        $j=Get-Content -LiteralPath (Join-Path $game '.chill-music-manager\bilibili\last.json') -Raw | ConvertFrom-Json
        $backup=Join-Path $game ('.chill-music-manager\bilibili\'+$j.Token+'\before\0.bin')
        $bytes=[IO.File]::ReadAllBytes($backup);[IO.File]::AppendAllText($backup,'bad backup')
        $inactive=Join-Path $game ($bilibili.Primary+'.disabled');$before=Hash $inactive
        try {$r=Call Undo $game bilibili;Assert (-not $r.Ok) '接受了损坏备份';Assert ((Hash $inactive) -eq $before) '撤回失败后文件被改动'}finally {[IO.File]::WriteAllBytes($backup,$bytes)}
        $r=Call Undo $game bilibili;Assert $r.Ok $r.Message
    }
    Test '初次安装撤回保留共享框架' {
        $fresh=Game '初次撤回'
        $r=Call Install $fresh netease;Assert $r.Ok $r.Message
        $r=Call Undo $fresh netease;Assert $r.Ok $r.Message
        Assert (-not(Test-Path -LiteralPath (Join-Path $fresh 'BepInEx\plugins\ChillNeteasePlaylist\ChillNeteasePlaylist.dll'))) '初装撤回失败'
        Assert (Test-Path -LiteralPath (Join-Path $fresh 'BepInEx\core\BepInEx.dll')) '共享框架被移除'
    }
    Test '损坏安装包在安装前被拒绝' {
        $badPackage=Join-Path $sandbox 'bad-package';Copy-Item -LiteralPath $Package -Destination $badPackage -Recurse
        $target=Join-Path $badPackage 'packages\bilibili\Install.ps1';[IO.File]::AppendAllText($target,"`n# modified")
        $fresh=Game '损坏安装包'
        $r=Call Install $fresh bilibili $badPackage;Assert (-not $r.Ok) '接受损坏安装器'
        Assert (-not(Test-Path -LiteralPath (Join-Path $fresh 'BepInEx'))) '损坏安装器写入游戏'
    }
    Test '目录链接和路径越界被拒绝' {
        $outside=Join-Path $sandbox 'outside';New-Item -ItemType Directory -Path $outside -Force | Out-Null
        $linked=Game '链接目录';New-Item -ItemType Junction -Path (Join-Path $linked 'BepInEx') -Target $outside | Out-Null
        $r=Call Install $linked bilibili;Assert (-not $r.Ok) '未拒绝链接目录'
        Assert (@(Get-ChildItem -LiteralPath $outside -Force).Count -eq 0) '写入了链接目标'
    }
    Test '游戏运行时阻止改动' {
        $running=Game '运行状态'
        $exe=Join-Path $running 'Chill With You.exe'
        $source=Join-Path $sandbox 'FakeGame.cs';[IO.File]::WriteAllText($source,'class FakeGame {static void Main(){System.Threading.Thread.Sleep(60000);}}')
        $csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
        & $csc /nologo /target:winexe ('/out:'+$exe) $source
        Assert ($LASTEXITCODE -eq 0) '测试进程编译失败'
        $process=Start-Process -FilePath $exe -WindowStyle Hidden -PassThru
        try {$r=Call Install $running bilibili;Assert (-not $r.Ok) '游戏运行时仍安装';Assert (-not(Test-Path -LiteralPath (Join-Path $running 'BepInEx'))) '运行保护未生效'}finally {if(-not $process.HasExited){$process.Kill();$process.WaitForExit()}}
    }
    Test '无效游戏目录无操作副作用' {
        $invalid=Join-Path $sandbox 'invalid';New-Item -ItemType Directory -Path $invalid -Force | Out-Null
        $r=Call Install $invalid bilibili;Assert (-not $r.Ok) '接受无效目录';Assert (@(Get-ChildItem -LiteralPath $invalid -Force).Count -eq 0) '无效目录被写入'
    }
    if($PreviousPackage) {
        $old=Get-Content -LiteralPath (Join-Path $PreviousPackage 'catalog.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        Test '从 v2.0.4 增装 QQ 官方页并撤回，原平台与记录保留' {
            $prior=Game '旧管理器增装官方页'
            $previousNetease=@($old.Plugins | Where-Object Id -eq netease)[0]
            $official=@($catalog.Plugins | Where-Object Id -eq qqofficial)[0]
            $r=Call Install $prior netease $PreviousPackage;Assert $r.Ok $r.Message
            $original=Hash (Join-Path $prior $previousNetease.Primary)
            $marker=Join-Path $prior 'BepInEx\config\qqofficial-fixture.cfg'
            [void][IO.Directory]::CreateDirectory((Split-Path -Parent $marker))
            [IO.File]::WriteAllText($marker,'previous configuration marker')
            $r=Call Install $prior qqofficial;Assert $r.Ok $r.Message
            Assert ((Hash (Join-Path $prior $official.Primary)) -eq $official.Targets[0].Hash) '新模块没有正确安装'
            $r=Call Undo $prior qqofficial;Assert $r.Ok $r.Message
            Assert (-not (Test-Path -LiteralPath (Join-Path $prior $official.Primary))) '新模块没有撤回'
            Assert ((Hash (Join-Path $prior $previousNetease.Primary)) -eq $original) '更改了旧网易云插件'
            Assert ([IO.File]::ReadAllText($marker) -ceq 'previous configuration marker') '更改了现有配置标记'
        }
        foreach($provider in @('netease','kugou','bilibili','ximalaya','saltplayer')) {
            Test ($provider+' 旧版升级、完整解码依赖、撤回和账号保留') {
                $upgrade=Game ($provider+'旧版升级')
                $oldPlugin=@($old.Plugins | Where-Object Id -eq $provider)[0]
                $newPlugin=@($catalog.Plugins | Where-Object Id -eq $provider)[0]
                $r=Call Install $upgrade $provider $PreviousPackage;Assert $r.Ok $r.Message
                $marker=Join-Path $upgrade ((Split-Path -Parent $newPlugin.Primary)+'\account\fixture.txt')
                New-Item -ItemType Directory -Path (Split-Path -Parent $marker) -Force | Out-Null
                [IO.File]::WriteAllText($marker,'upgrade sentinel only, no credentials')
                $markerHash=Hash $marker
                $r=Call Install $upgrade $provider;Assert $r.Ok $r.Message
                foreach($t in $newPlugin.Targets){Assert ((Hash (Join-Path $upgrade $t.Path)) -eq $t.Hash) ('升级文件错误 '+$t.Path)}
                $r=Call Undo $upgrade $provider;Assert $r.Ok $r.Message
                foreach($t in $oldPlugin.Targets){Assert ((Hash (Join-Path $upgrade $t.Path)) -eq $t.Hash) ('撤回文件错误 '+$t.Path)}
                foreach($t in $newPlugin.Targets){if($t.Path -notin $oldPlugin.Targets.Path){Assert (-not(Test-Path -LiteralPath (Join-Path $upgrade $t.Path))) ('新增文件未撤回 '+$t.Path)}}
                Assert ((Hash $marker) -eq $markerHash) '账号目录标记被修改'
            }
        }
    }
    Test 'WinForms 界面真实渲染' {
        $image=Join-Path $sandbox 'preview.png'
        $process=Start-Process -FilePath (Join-Path $Package 'ChillMusicManager.exe') -ArgumentList @('--game',('"'+$game+'"'),'--render',('"'+$image+'"')) -WindowStyle Hidden -PassThru -Wait
        Assert ($process.ExitCode -eq 0 -and (Test-Path -LiteralPath $image)) '界面渲染失败'
        $ui=Get-Content -LiteralPath ($image+'.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        Assert ($ui.Status.Diagnostics.Blockers.Count -eq 0) ('界面后端扫描失败：'+($ui.Status.Diagnostics.Blockers -join ';'))
        Assert (@($ui.Status.Plugins | Where-Object {$_.Enabled -and -not $_.NeedsRepair}).Count -eq $catalog.Plugins.Count) '图形界面未正确识别全部插件'
        Assert ($ui.InstallEnabled -and $ui.DisableEnabled) '图形界面操作按钮状态错误'
    }
} finally {
    [pscustomobject]@{Package=$Package;Fixture=$game;Sandbox=$sandbox;Results=$results.ToArray();Passed=@($results | Where-Object Passed).Count;Total=$results.Count} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'test-results.json') -Encoding UTF8
}
