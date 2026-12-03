#requires -Version 5.1
#requires -PSEdition Desktop
# Run with Windows PowerShell against the executable produced by Build.ps1.
param([string]$Package=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Web.Extensions
$manager=[Reflection.Assembly]::LoadFrom((Resolve-Path (Join-Path $Package 'ChillMusicManager.exe')).Path)
$type=$manager.GetType('ManagerWindow',$true)
$private=[Reflection.BindingFlags]'Instance,NonPublic'
$game='C:\Fixture\Chill'
$form=$type.GetConstructor($private,$null,[type[]]@([string],[bool]),$null).Invoke(@($game,$false))
$serializer=New-Object System.Web.Script.Serialization.JavaScriptSerializer

function Field([string]$Name) { return ,$type.GetField($Name,$private).GetValue($form) }
function Set-Field([string]$Name,$Value) { $type.GetField($Name,$private).SetValue($form,$Value) }
function Invoke-Form([string]$Name,[object[]]$Arguments) {
    [void]$type.GetMethod($Name,$private).Invoke($form,$Arguments)
}
function Require($Condition,[string]$Message) { if (-not $Condition) { throw $Message } }
function Expect([bool]$Enabled,[string]$Text) {
    Require ((Field 'suite').Enabled -eq $Enabled) "Unexpected button state for $Text"
    Require ((Field 'suiteNotice').Text.Contains($Text)) "Suite notice missing $Text"
}
$modules=@(foreach ($id in 'hub','netease','qqofficial','kugou','bilibili','ximalaya','saltplayer','speed','progress') {
    @{Id=$id;Name=$id;PackageOk=$true;Version='1.0';Conflict='';NewerInstalled=$false}
})
$state=@{Ok=$true;Plugins=$modules;Diagnostics=@{Blockers=@();Messages=@()}}
function Apply-State {
    $status=$serializer.DeserializeObject(($state | ConvertTo-Json -Depth 6 -Compress))
    Set-Field 'currentStatus' $status
    Set-Field 'scannedPath' $game
    Invoke-Form 'LoadStatus' @( $status )
    $table=Field 'table'
    $table.CurrentCell=$table.Rows[0].Cells[0]
    Invoke-Form 'UpdateButtons' @()
}
try {
    $paths=Field 'paths'
    $paths.Text=''
    Expect $false '选择游戏目录'
    $paths.Text=$game
    Expect $false '扫描 / 刷新'
    Apply-State
    Expect $true '已就绪'
    Set-Field 'jobAction' 'Status'
    Invoke-Form 'SetBusy' @($true)
    Expect $false '正在扫描'
    Invoke-Form 'SetBusy' @($false)
    $modules[2].Conflict='旧 QQ 音乐插件已占用 F9，请在原管理器停用旧插件。'
    Apply-State
    Expect $false 'F9'
    Require ((Field 'install').Enabled) 'A QQ conflict disabled installation of the selected hub module'
    $modules[2].Conflict=''
    $modules[3].PackageOk=$false
    $modules[1].NewerInstalled=$true
    $modules[1].InstalledVersion='2.0'
    $state.Diagnostics.Blockers=@('请保存并正常退出游戏后再操作。')
    $state.Plugins=@($modules | Where-Object { $_.Id -ne 'saltplayer' })
    Apply-State
    Expect $false '4 项'
    $report=(Field 'output').Text
    foreach ($marker in '退出游戏','网易云音乐已装 2.0','酷狗音乐的安装包校验失败','缺少椒盐') {
        Require ($report.Contains($marker)) "Missing global or module detail: $marker"
    }
    Require (-not (Field 'install').Enabled) 'Global blocker allowed a single module install'
    $state.Diagnostics.Blockers=@()
    $state.Plugins=$modules
    $modules[1].NewerInstalled=$false
    $modules[3].PackageOk=$true
    $modules[8].PackageOk=$false
    Apply-State
    Expect $true '已就绪'
    $paths.Text='C:\AnotherFixture'
    Expect $false '扫描 / 刷新'
    Write-Output 'PASS suite status: ready, busy, path change, conflict on unselected module, integrity, newer version, missing module, global blocker, optional module'
} finally { $form.Dispose() }
