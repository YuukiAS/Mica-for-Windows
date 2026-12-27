# 双屏亮度浮层 · W1

两个原型操作同一组样例。打开任一 EXE，点通知区域里的蓝色太阳图标打开面板，再点一次收起。先单独调右侧笔记本，再打开「联动两块屏幕」并调左侧便携屏。按 Esc 收起，再次打开应保留两边的读数。「恢复图书馆日常」会取消联动并恢复 58% 和 32%。「退出」移除本进程的图标并结束程序。

两边都只在内存中改变模拟值。无硬件读写、开机自启、安装、外部账户或配置文件。托盘入口读取指针所在工作区和 DPI 来定位窗口。关闭联动时保留当时两边的数值，开启联动从下一次调节起生效。

## 构建与无干扰检查

在 Windows 11 x64 上使用 .NET 10 SDK、PowerShell 7。从仓库根目录运行。构建产物默认在 `prototypes/brightness/artifacts/`，也可先设置 `$env:MICA_OUT` 到独立目录。工作站按整机规则排队构建。

```powershell
dotnet build prototypes/brightness/Brightness.slnx -c Release -m:1 --disable-build-servers
./prototypes/brightness/Verify.ps1
```

`Verify.ps1` 分别带 `--verify <目录>` 启动实际的 WPF 与 WinUI EXE。它们在始终不显示的窗口内操作滑块与开关，通过原生自动化接口点击收起和恢复按钮，核对数字、开关、收起事件触发及面板完整性，输出控件画面 `panel.png` 和结果 `result.txt`，然后退出。该路径在创建通知区域图标前返回，不截取桌面。

测试读取两个窗口的置顶配置、WinUI 的原生边框和标题栏设置、WPF 的滑轨填充与按钮边框。托盘判定使用模拟时钟，覆盖先失焦后收到同一次点击的顺序。失焦后的 250 毫秒内忽略紧随其后的托盘点击。窗口从可见变为隐藏、实际遮挡顺序、圆角和阴影都需要在桌面上另验。

## 交互检查

需要用户在场时单独运行以下任一 EXE。首次启动后若未在通知区域看到图标，请展开隐藏图标。不要移动另一应用的窗口来做检查。

```powershell
$bin = if ($env:MICA_OUT) { "$env:MICA_OUT/bin" } else { "prototypes/brightness/artifacts/bin" }
& "$bin/Mica.Wpf/release_win-x64/Mica.Wpf.exe"
# 在 WPF 面板内退出后，再对照 WinUI
& "$bin/Mica.WinUI/release_win-x64/Mica.WinUI.exe"
```

- 分别从常驻区和溢出区打开，检查滑块获得焦点和方向键微调。面板可见时再次点击同一图标，应收起且不立刻弹回。稍候再点击应能重开并保留读数。
- 验证 Esc、失焦关闭和焦点归还。查看浮层与任务栏的实际遮挡顺序，检查 WinUI 原生边框的圆角和阴影。
- 在 200%、225%、250% 和左右屏 225% / 250% 的环境下，检查边缘定位、文字清晰度、手柄与按钮可达性。
- 比较两边冷启动、连续开关十次的延迟、闪白、空闲内存与句柄增长，再分别复测睡眠唤醒。记录环境与数据后再选框架。

## 两套实现

| 项目 | 原生控件 | 托盘 |
| --- | --- | --- |
| Wpf | WPF-UI 4.3.0 | H.NotifyIcon.Wpf 2.4.1 |
| WinUI | Windows App SDK 2.0.1，应用本地运行时 | WinUIEx 2.10.0 |

`Core/` 保存样例状态及定位计算，使用 CsWin32 0.3.382 生成窗口与工作区调用。`Shared/` 复用面板事件和验证流程。各端原生 XAML 保留独立的主题和控件样式，两套均使用强调色 `#075FC6`、主文本 `#172435`、面板圆角 12。选型依据见 [PR #2](https://github.com/YuukiAS/Mica-for-Windows/pull/2)。

| WPF Fluent | WinUI 3 |
| --- | --- |
| ![WPF 隐藏窗口中的模拟双屏](evidence/wpf.png) | ![WinUI 隐藏窗口中的模拟双屏](evidence/winui.png) |
