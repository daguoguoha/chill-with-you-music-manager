# QQ 面板离线生命周期回归

在 Windows 下，把 `-PlayerRoot` 指向带 BepInEx 5 的《放松时光》Mono 游戏目录或测试副本。脚本默认检查当前包内的 QQ 插件，也可用 `-PluginPath` 指定待比较的 DLL。

```powershell
.\RunPanelLifecycle.ps1 -PlayerRoot 'D:\Fixtures\Chill with You'
```

脚本从输入目录读取引擎、首个场景和 BepInEx，在当前测试目录创建临时副本。副本使用专用 Unity 身份 `CmmUnit / QQPanelTest`（名称末尾可能带下划线），引擎可在该身份的 LocalLow 目录写入缓存。引擎加载空启动回调、生产 QQ 插件和观察用插件。测试无需账号、网络响应或截图，完成后清理工作副本。

观察用插件在第 0 帧记录 BepInEx 创建的原始实例，在 Boot 场景加载并运行八帧后检查该实例和面板。测试给生产 `Update` 提供模拟窗口焦点与 F9 信号，分别验证按下、保持、释放和再次按下时的开关状态。旧版 DLL 会在 Boot 后报告原始插件被销毁并返回 1，修复后的版本输出 `PASS` 并返回 0。
