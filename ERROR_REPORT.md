# 错误报告导出

管理器2.0新增“导出错误报告”。扫描游戏目录后点击该按钮，选择游戏目录之外的ZIP文件名。无需先关闭游戏；导出只读游戏文件，不修改账号或插件。已有同名报告不会覆盖，请换一个名称。报告不会自动上传。

ZIP中包含report.json和说明.txt。report.json记录随包版本、已安装程序集版本、启停状态、目标文件SHA256与完整性、Windows/CLR/媒体组件是否存在、代理环境变量是否配置，以及最近错误的固定分类、异常类型和可识别阶段/状态码。哈希不匹配也可能是安装了其他版本，应结合版本判断。

日志按最多8MB/最近5000行读取，只保留最多200条结构化错误。缺失或正在被独占的日志仍能导出部分报告；LogState和LogTruncated说明是否缺失、不可读或截断。无法读取的插件文件单独标记unavailable。报告不包含原始日志、账号/配置内容、Cookie、二维码/密钥、歌曲信息、完整网址、本机路径和代理地址。

CLI示例：`powershell -NoProfile -ExecutionPolicy Bypass -File Manager.ps1 -Action Export -GameDirectory "D:\Games\Chill with You Lo-Fi Story" -OutputPath "D:\Reports\ChillMusic.zip"`。

测试入口为tests/DiagnosticsTests.ps1，覆盖敏感信息哨兵、共享读、日志缺失、边界截断、错误分类、文件损坏、停用状态、无覆盖/无修改及真实界面渲染。

## QQ 音乐歌单诊断

新版 QQ 插件读取歌单失败时，通过“QQ 音乐选歌”日志源写入一条警告，例如 `stage=歌单 code=QQ_HTTP_429`。成功和主动取消均不产生错误记录。管理器导出时使用 `Provider=qqofficial`、`Schema=1` 和 `DiagnosticsRevision=3`。报告字段与原五平台相同，旧插件没有写入的故障无法追溯。

| Category | Code 和含义 |
| --- | --- |
| auth | `QQ_AUTH` 表示密钥格式或接口授权校验失败。HTTP 401、403 分别保留为 `QQ_HTTP_401`、`QQ_HTTP_403`。 |
| rate-limit | `QQ_HTTP_429` 表示服务端返回限流状态。 |
| network | `QQ_NETWORK` 表示连接或传输失败。其他可识别的 HTTP 3xx–5xx 状态保留为 `QQ_HTTP_<状态码>`。 |
| pagination | `QQ_PAGE_REPEAT`、`QQ_PAGE_CHANGED`、`QQ_PAGE_INCOMPLETE`、`QQ_PAGE_LIMIT` 分别表示分页重复、总数变化、页数据不完整和超过读取上限。 |
| response / unavailable / input / other | `QQ_RESPONSE` 表示响应格式异常，`QQ_UNAVAILABLE` 表示歌单不可用或接口拒绝请求，`QQ_INPUT` 表示输入有误，`QQ_OTHER` 表示其他读取故障。 |

仅实际 HTTP 状态会填入 `HttpStatus`，其余情况为 `null`。QQ 日志与报告只传递固定诊断代码。个人密钥、Cookie、歌单链接、账号、响应正文和异常原文均不进入这条记录。管理器对无法完整匹配的 QQ 警告只保留级别和平台，分类为 `other`。
