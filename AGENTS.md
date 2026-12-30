# UU 远程防窥维护约定

供 Codex 等编程助手在本仓库内使用。先读 [README](README.md) 和 [使用说明](使用说明.md)，再用 `git status --short --branch` 和 `git diff` 确认当前分支及用户改动。按任务选择下表中的入口，保留已有修改和未跟踪文件。

## 从哪里开始

| 任务 | 实现入口 | 优先检查 |
| --- | --- | --- |
| 主面板、状态图、缩放 | `Dashboard.cs` 的 `Present`、`FitDpi` 和 `Program.cs` 的 `RefreshPanel` | 遮罩测试中的五种窗口尺寸、100% 至 200% 缩放、Tab 顺序、预览和正式状态 |
| UU 连接判定、提醒 | `SessionMonitor.cs` 的 `HostProbe`、`Reminder` 和 `Program.cs` 的 `UpdateInputMode` | 提醒测试，覆盖连接状态未知、短时漏检、提前结束预览、断开重连 |
| 多屏覆盖、窗口层级、键盘 | `PrivacyScreen.cs` 的 `PrivacyScreen`、`CoverOrder` 和 `Program.cs` 的 `Rebuild`、`RequestFromCover` | 遮罩测试，检查置顶弹窗、隐藏和最小化恢复、焦点、远端输入穿透 |
| 本机验密、控制端退出 | `Unlock.cs` 和 `Program.cs` 的 `RequestPassword`、`RequestExit` | 密码框空白聚焦、失焦清空、退出前复查连接，分开验证本机和控制端 |
| 托盘、守护、指针恢复 | `Recovery.cs` 的 `GuardLease`、`Recovery`、`StreamCursor` 和 `Program.cs` 的 `SyncPointer` | 守护测试、提醒测试中的重启限额、遮罩测试中的模拟光标检查 |

## 必须保持的行为

- **区分连接与防窥。** 开机自启动只在登录 Windows 后启动检测。持续连接约 3 分钟提醒一次，预览不消耗本次提醒。正式开启或明确跳过后，本次连接不再提醒。连续两次检测到断开后才开始新一轮。断开 UU 不自动撤罩。
- **区分预览与正式开启。** 预览 15 秒后结束，可提前结束。正式防窥需解锁或通过控制端确认。主面板不再显示“串流唤醒”。保留实体屏右下角小锁和托盘 **本机密码解锁…** 入口，两者都要验密。
- **保护远端输入。** 仅在确认未串流且遮罩有焦点时，用单独的空格或回车按下再松开唤醒，松开时复核连接。长按不重复触发，唤醒键不进入密码框或提交密码。移动鼠标、点击遮罩空白处不唤醒。串流中或连接状态不确定时停用键盘唤醒，不注册全局快捷键。
- **保护本机密码。** 密码框必须先取得前台和输入焦点才能接收输入。Esc、失焦或闲置 15 秒要清空并关闭输入框，保留遮罩。控制端点 **退出防窥模式** 后按顺序点选四个数字，完成时再确认串流有效。连接不能确认时回到本机验密。“忘记密码”只提供提示。
- **保护实体屏。** 分屏覆盖，保持采集排除和远端点击穿透。只修复自身窗口层级，不激活其他应用。遮罩恢复中应明确提示可能有屏幕未覆盖。保留指针开关、退出和异常恢复路径。守护替换须保留原托盘进程，正常退出不得触发重启。

## 构建和离线验证

在 Windows x64 仓库根目录使用同一个 **64 位 PowerShell 7** 会话。先运行准备段，再按改动运行对应测试。构建使用系统 .NET Framework 的 x64 编译器，保持其支持的 C# 语法。检查脚本来源，遵守本机执行策略。

### 准备隔离副本

仓库跟踪了 `UUPrivacy.exe`，直接执行 `.\build.ps1` 会覆盖它。下面只复制指定输入并逐个核对摘要，同时避免某些同步目录的隐藏属性导致编译器报 `CS2001`。

```powershell
$ErrorActionPreference = 'Stop'
$out = Join-Path $env:TEMP ("UU-check-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$out\tests" | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'Missing x64 compiler' }
$sources = 'Program.cs','Dashboard.cs','PrivacyScreen.cs','SessionMonitor.cs','Unlock.cs','Recovery.cs'
$inputs = $sources + @('build.ps1','check-reminder.ps1','privacy-lock.ico','tests\CheckCover.cs','tests\CheckGuard.cs')
foreach ($file in $inputs) {
    $src = (Get-Item -Force -LiteralPath $file).FullName
    $dst = Join-Path $out $file
    [IO.File]::WriteAllBytes($dst, [IO.File]::ReadAllBytes($src))
    if ((Get-FileHash -LiteralPath $src).Hash -ne (Get-FileHash -LiteralPath $dst).Hash) { throw $file }
}
Write-Output $out
```

### 构建与提醒

`check-reminder.ps1` 从自身所在目录加载 `UUPrivacy.exe`。保持脚本和新构建在同一目录，以免测到仓库里的旧程序。

```powershell
& "$out\build.ps1" -OutputFile "$out\UUPrivacy.exe"
& "$out\check-reminder.ps1"
```

### 遮罩与面板

`tests/CheckCover.cs` 使用私有桌面，`CANDIDATE` 会启用层级回归检查。不要切换到该桌面。输出的 `panel.png` 和 `panel-active.png` 仅供本轮检查。

```powershell
Push-Location -LiteralPath $out
try {
    & $csc /nologo /platform:x64 /target:exe /codepage:65001 /define:CANDIDATE /main:UUPrivacy.CoverCheck /out:CheckCover.exe tests\CheckCover.cs @sources
    if ($LASTEXITCODE -ne 0) { throw 'Cover build failed' }
    .\CheckCover.exe
    if ($LASTEXITCODE -ne 0) { throw "Cover check failed ($LASTEXITCODE)" }
} finally { Pop-Location }
```

### 守护与异常恢复

`tests/CheckGuard.cs` 使用独立测试进程模拟挂起、替换、异常终止和正常退出。保留 `GUARD_TEST`，避免写入正式生命周期日志。不要手动挂起或结束正在使用的防窥进程。

```powershell
& $csc /nologo /platform:x64 /target:exe /codepage:65001 /define:GUARD_TEST /main:UUPrivacy.GuardCheck "/out:$out\CheckGuard.exe" "$out\tests\CheckGuard.cs" "$out\Recovery.cs"
if ($LASTEXITCODE -ne 0) { throw 'Guard build failed' }
& "$out\CheckGuard.exe"
if ($LASTEXITCODE -ne 0) { throw "Guard check failed ($LASTEXITCODE)" }
```

编译和测试均须正常结束，检查进程退出码和各组 `PASS`。若出现 `wake on release` 等偶发断言，记录首个失败、环境和原样复跑结果。不要放宽断言或把重试通过写成首次通过。收尾只清理本轮 `$out` 下确认无用的产物。

## 需要用户配合的实机检查

1. 涉及实际置顶、指针切换、键鼠或远程连接时，先确认用户能同时观察实体屏与控制端。使用 **预览 15 秒**，不要抢占日常桌面、代输密码或改动用户设置。
2. 逐块检查任务栏、输入法候选框、通知和弹窗。分别核对手机与电脑控制端的指针、拖动、远端打字和密码框隔离。不要用控制端画面推断实体屏已遮挡。必要时由用户手动运行 `tests/CheckInputSource.cs` 对应的独立工具，只用测试按键，禁止输入密码。
3. 自动检测依赖 UU 被控进程和 NVIDIA 编码活动。不同显卡、采集方式或控制端需分别记录。私有桌面通过不能替代实机验收，应用遮罩也不能替代 Windows 锁屏。

## 文档、隐私与发布

- 纯文档修改先查链接、锚点、截图、命令和 `git diff --check`。界面变化时核对 [关闭](docs/idle.png)、[预览](docs/preview.png)、[开启](docs/protected.png) 三张图。用示例状态渲染，禁止上传真实桌面、账户、私人壁纸、密码、注册表内容或原始日志。
- 只暂存本轮具名文件。核对 `git diff --cached --name-only` 和 `git diff --cached --check`。分别报告代码检查、实际跑过的测试和未验收环境。
- 推送源码、发布新版、更新本机是独立操作。只按明确授权执行。文档更新保留现有 EXE、标签和发布附件。升级时遵循[保留设置升级](使用说明.md#保留设置升级)，确保实体屏可安全显示后再解除防窥，不导出密码。
