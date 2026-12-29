# Velopack RC1 安装验收记录

2026-12-29，CUHK Workstation。基线为 [PR #14](https://github.com/YuukiAS/Mica-for-Windows/pull/14) 的 `d8630e47f261be2dbf1dd76e36d1bc4119ff6121`。**正式包尚未安装，安装验收 0/6，实装截图 0/5。** 本次保留本地候选，未向现有安装分发更新。

## 候选身份

RC1 是验收批次名。沿用 [项目版本](../../src/Mica.App/Mica.App.csproj) 和 [打包脚本](../../packaging/Pack.ps1) 生成未签名的 Windows x64 自包含安装包。包内产品 `YuukiAS.Mica` 版本 `0.1.0` 低于当前安装的 `0.1.1`，不能作为该安装的升级包。

| 文件 | 字节 | SHA-256 |
| --- | ---: | --- |
| `YuukiAS.Mica-win-Setup.exe` | 101854916 | `99152cb46b327f87260029045a1dbf900f069f1eb6d6613756075a888a5f7701` |
| `YuukiAS.Mica-0.1.0-full.nupkg` | 94336196 | `d0ef744febf262ca101cac2e373ccfd619d641e305613206177631a8f2e10f9b` |

Setup 内嵌完整包的 SHA-256 与独立 nupkg、`releases.win.json` 一致，归档 CRC 校验通过。包内主程序集与本次发布输出一致，产品版本含上述完整提交号。核对了亮度与调色预设、蓝牙回连与 WinRT 服务查询、LocalSend v2.2、Gemini 高亮 PDF 的程序集及入口标识，以及图标、WPF 运行时、WebView2 加载器和 PDFium。正式主程序集不含冒烟入口。这些检查只证明打包内容。

## 为什么不能在本账户试装

- Windows 已登记同一产品和开始菜单快捷方式。包清单指定 `Mica.App.exe`、`StartMenuRoot` 和 `velopack.YuukiAS.Mica`。当前安装根目录为 `%LOCALAPPDATA%\YuukiAS.Mica`。仅更换解压目录仍会共用产品登记和快捷方式。
- [启动逻辑](../../src/Mica.App/App.xaml.cs) 在同一用户和会话使用 `YuukiAS.Mica.Tray` 与 `YuukiAS.Mica.Show`。第二次启动会通知日常实例显示窗口。[自启命令](../../src/Mica.App/StartupEntry.cs) 在互斥检查前执行，写入或删除当前用户 Run 键的 `YuukiAS.Mica`。日常项原本不存在。
- [卸载钩子](../../src/Mica.App/Installer.cs) 在 WPF 启动前直接调用 `StartupEntry.Disable()`，不会先核对登记命令的路径。应用代码没有按进程名结束实例的逻辑。[安装说明](../../src/README.md) 说明卸载会关闭安装目录内的进程。未验证安装器如何处理同产品的既有目录和进程。
- 预设 `colors.json`、耳机偏好 `headset.txt`、传输身份及信任数据 `transfer/` 都位于上述产品目录。Gemini 打印的 WebView2 配置在临时目录的 `YuukiAS.Mica.Export/WebView2`。本轮保留日常配置，未迁移或清理。应用卸载钩子没有显式删除这些文件，安装器对同根配置的实际处理仍待验证，不能承诺保留。

## 正式包全周期

六项均为 `REAL_GATE`。在用户指定的独立 Windows 测试环境中，先确认没有同产品安装、配置、快捷方式或启动登记，并使用独立登录桌面。按上表验证候选后再执行下列检查。

| 项目 | 本轮边界与续验要求 |
| --- | --- |
| 1. 全新安装 | 未运行 Setup。核对安装目录、快捷方式目标、进程路径和通知区图标。 |
| 2. 单实例 | 未启动正式 EXE。重复打开后核对同一 PID 唤醒面板，无第二个常驻进程。 |
| 3. 五模块浅色界面 | 未采集实装图。主面板、调色与预设、蓝牙、LocalSend、Gemini 导出各需一张仅含应用内容的图片，验真后存入 `docs/design/pairs/installed-unified/`。 |
| 4. 登录自启 | 未写 Run。仅在独立测试账户核对启用时的精确路径，再关闭并确认值消失。 |
| 5. 退出 | 未测安装版。仅在允许写入的独立显示环境备份并验证原始曲线，退出后逐项比对 768 个值，核对进程和监听端口归零。 |
| 6. 卸载 | 未运行卸载器。检查目录、快捷方式、卸载登记和自启项，单独记录合成配置的实际去留。 |

## 本轮可验证的范围

- **UNIT / FIXTURE**　.NET SDK 10.0.405，`dotnet test src/Mica.slnx -c Release -m:1 --disable-build-servers` 全量通过 86/86，0 失败，0 跳过。使用本地依赖缓存。以 `dotnet publish src/Mica.App/Mica.App.csproj -c Release -r win-x64 --self-contained true -m:1 --disable-build-servers` 发布，再用 `packaging/Pack.ps1` 和 Velopack 1.2.161 打包。
- **非安装诊断**　在已登录的 Windows 会话 1 通过 `schtasks /IT` 运行独立的 `MicaSmoke=true` Release EXE。构建目录中的测试代码为托盘指定独立标识，按缩放换算离屏窗口边界，使用按进程隔离的互斥锁和事件、临时配置、合成显示器、耳机、文件与对话。未改 XAML、正式入口或仓库业务代码。通过托盘命令和 WPF 控件打开五个模块，逐张查看了浅色控件渲染图。未验证通知区图标可见性、物理点击或重复双击。
- **退出与隔离**　诊断进程 32136 退出码 0，4 个定时器全部停止，进程和子进程无残留。仅监听回环 TCP 51567、UDP 62804，退出后均已释放。6450 K 仅应用在内存中的模拟曲线，退出后已还原。硬件 Gamma 仅读取，前后 768/768 相同，硬件写入与恢复仍待验。未请求蓝牙连接或使用真实 Gemini 账号。日常进程 96564 的启动时间和路径未变，原快捷方式仍在，Run 项仍不存在。
- **资源**　19:34 至 19:48（香港时间）共 237 次采样，最低可用内存 27469 MiB。整机已用空间净变化为 C −21.2 MiB、D +3962.6 MiB、G −20.1 MiB，包含其他任务。首次外层等待超时后继续监测同一进程，确认前序任务释放共享锁后才开始测试。各次构建串行，锁已释放。
