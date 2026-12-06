# QQ 面板生命周期与独立 F9 回归

在 Windows 上，从仓库根目录运行。需要带 BepInEx 5 的《放松时光》Mono 玩家目录、.NET Framework 4.x 编译器和待验的 QQ 插件 DLL。源码检出若缺少包内 DLL，可从对应发行包取出 DLL，用 `-PluginPath` 指定。

```powershell
$game = 'D:\Fixtures\Chill with You'
$qq = 'D:\Release\ChillQQOfficial.dll'
.\tests\qqofficial\RunPanelLifecycle.ps1 -PlayerRoot $game -PluginPath $qq
.\tests\qqofficial\RunPanelLifecycle.ps1 -PlayerRoot $game -PluginPath $qq -Graphics
```

两次运行都从输入目录只读复制引擎、首场景和加载器，在系统临时目录的副本中加载指定 DLL。副本有独立的 BepInEx 配置和 Unity 身份 `CmmUnit / QQPanelTest`，引擎可能在该身份的 LocalLow 目录写入缓存。测试无需登录或加载歌单。

| 入口 | 操作和判定 |
| --- | --- |
| 默认，无图形 | 生产 `Update` 每帧读取一次模拟的焦点和 F9 原始状态。长按 24 帧打开、松开，长按 24 帧关闭、松开，再做两次短按，各按 1 帧，中间松开 1 帧。逐帧核对可见性，正常退出时输出 `PASS simulated-f9`。 |
| `-Graphics`，隔离窗口 | 聚焦窗口，先松开 F9。按左上角提示按住，看到 `Release F9` 再松手，共四轮，观察面板依次开、关、开、关。保持窗口焦点。此模式使用生产输入路径，观察器另采样 Windows F9 键态。正常退出时输出 `PASS physical-f9`。 |

探针记录启动时的插件、宿主和面板实例，从首场景加载后的第 8 帧开始核对三者仍存活且宿主、面板均已启用。每轮只允许按下时改变可见性，长按和松手期间须保持当前状态。两种模式均要求所有检查点完成、结果与模式匹配、进程退出码为 0。

## 定位失败

失败时，控制台给出待完成的检查点和 `tests/failure-qq-panel-<随机编号>/`。先读 `summary.txt` 查看模式、待验 DLL 的 SHA-256、各阶段的观测时间、预算和退出状态，再读 `frames.log` 和 `lifecycle.txt` 对照按键轮次、帧号、可见性及失败码。

| 正在等待 | 排查位置 | 每阶段预算 |
| --- | --- | --- |
| `probe-awake`、`probe-ready` | Unity 启动、BepInEx 装载、探针初始化 | `-StartupTimeoutSeconds`，默认 40 秒 |
| `scene-loaded`、`input-ready` | 首场景回调、后续 8 帧、原始实例和输入准备 | `-SceneTimeoutSeconds`，默认 40 秒 |
| `cycle-1` 至 `cycle-4` | 本轮按下、保持和释放；`hold-ready-N` 表示已达到最少保持帧数 | `-InputTimeoutSeconds`，每轮默认 40 秒 |
| `result-written`、`player-exit` | 结果落盘、Unity 退出 | `-ExitTimeoutSeconds`，默认 10 秒 |

`compiler.log`、`player.log`、`LogOutput.log` 从首行扫描，只保留已知编译错误码、引擎或加载器事件、异常类别及原始行号。探针日志只保留约定字段。文件末尾记录总行数和省略行数，缺失文件标记为 `[missing]`。原始消息、路径、网址、账号和配置内容不进入诊断副本。测试工作副本在收尾时删除。

## 完整 Windows 游戏复测

用已装待验 DLL 的游戏启动到首场景，记录游戏 Build、插件 DLL 的 SHA-256 和窗口焦点。面板初始关闭时直接按住 F9 两秒，观察面板只打开一次；松开后保持打开。再长按两秒并松开，观察只关闭一次。随后连续短按两次，中间松开，应先开后关。全程不经 F4；逐步记录实测结果。隔离副本未加载完整游戏逻辑及其他插件，整套游戏共存情况需在此步骤验证。
