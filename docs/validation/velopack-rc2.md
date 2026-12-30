# Windows 隔离 RC 安装验收

2026-12-29，CUHK Workstation 已登录桌面会话 1。基于 [PR #15](https://github.com/YuukiAS/Mica-for-Windows/pull/15) 的 `786fdb1a5792d10abaddd2ea826bd67d0a831ba9`。**独立安装全周期 6/6，浅色实装截图 5/5。** 本次只验证安装与应用生命周期。真实耳机冷连及硬件 Gamma 写入后恢复仍待单独验收。

## 候选和隔离

从仓库根目录运行 `packaging/Pack.ps1 -Channel rc`。脚本在独立目录重新发布自包含 Windows x64 应用，生成未签名安装包与 SHA-256 文件。使用 .NET SDK 10.0.405 和 Velopack 1.2.161。安装前核对清单、可执行文件、包内程序集、快捷方式、更新索引和内嵌完整包。

| 文件 | 字节 | SHA-256 |
| --- | ---: | --- |
| `YuukiAS.Mica.RC-rc-Setup.exe` | 101862682 | `bb24dced410ac3deca866e123352c1af0681f1e38e53814a9f2bbe9599575b2c` |
| `YuukiAS.Mica.RC-0.2.0-rc.1-rc-full.nupkg` | 94343962 | `79e3238a631b941cb2645efd94fd010eed6d002742a39c1fc68ee3c5645de0ad` |

- 独立 AppId、当前用户 Run 值名和本地应用数据目录名均为 `YuukiAS.Mica.RC`。主程序为 `current\Mica.RC.exe`。卸载钩子只清除名下指向自身的启动命令。预设、耳机设置、互传身份和 WebView2 临时配置均按通道隔离。
- 互斥锁和唤醒事件分别为 `YuukiAS.Mica.RC.Tray` 和 `YuukiAS.Mica.RC.Show`。通知区图标使用独立 GUID。开始菜单项为 `Mica for Windows RC`，应用标识为 `velopack.YuukiAS.Mica.RC`。
- 包通道为 `rc`，索引为 `releases.rc.json`。本版未配置在线更新服务，未发布安装包。实装 `sq.version` 为 `0.2.0-rc.1`，Windows 卸载登记的 `DisplayVersion` 显示 `0.2.0`。安装目录的主程序集与包内 SHA-256 一致。

## 安装全周期

安装前确认 RC 目录、启动项、卸载项、快捷方式、进程和通知区图标均不存在。使用登录用户的交互式计划任务，静默安装后运行同一安装目录中的 `Mica.RC.exe --verify-installed`。该参数仅在 RC 构建中启用离屏夹具。主程序使用正式的单实例事件、通知区图标、窗口和退出流程。夹具替代显示器、蓝牙设备、传输身份与会话数据，配置写入本次临时目录。

| 检查 | 实测 |
| --- | --- |
| 1. 安装与托盘 | Setup 退出码 0，快捷方式指向 RC 主程序。PID 53184 位于会话 1，`Shell_NotifyIconGetRect` 返回有效范围。 |
| 2. 单实例 | 再次启动同一主程序，PID 89312 返回 0。原进程收到唤醒事件并显示离屏面板，只保留一个 RC 实例。 |
| 3. 五个模块 | 对已显示的 WPF 控件按 192 DPI 输出 PNG。逐张检查标题、状态、按钮和隐私范围，见下表。 |
| 4. 自启 | `--startup-on` 后回读到带引号的 RC 完整路径，`--startup-off` 后该值消失。未重启电脑或重新登录。 |
| 5. 退出 | RC 返回 0，进程、子进程和托盘图标消失。仅监听回环 TCP 55506、UDP 56270，退出后均已释放。6450 K 模拟曲线恢复原值。硬件 Gamma 仅读取，退出和卸载后与安装前逐项相同，768/768。 |
| 6. 卸载 | 按独立卸载登记运行 RC 的 `Update.exe --uninstall --silent`，退出码 0。RC 根目录、快捷方式、卸载项、Run 项和进程均不存在。自启在卸载前已关闭，未单测带自启项直接卸载。 |

安装前、安装后、托盘启动、唤醒、开关自启、退出和卸载后，日常版 `0.1.1.0` 的 PID 96564、进程路径、启动时间、主窗口句柄、安装目录条目与修改时间、快捷方式目标与元数据、卸载版本和 Run 状态一致。基线中没有日常版 Run 值或单独的耳机、预设和互传配置。未读取个人配置内容。

## 实装截图与已有画框

五张图只包含应用自身的合成内容。通过托盘命令和 WPF 控件事件操作，未模拟物理鼠标、键盘或截取桌面。下表为作者核对，非作者复审与用户审图尚未完成。

| 实装图 | 已有画框 | 画面与差异 |
| --- | --- | --- |
| [主面板](../design/pairs/installed-rc2/main.png) | [MW-004](../design/pairs/MW-004-figma.png) | 一台外屏，亮度 68%。画框为双屏。 |
| [调色预设](../design/pairs/installed-rc2/presets.png) | [MW-008](../design/pairs/MW-008-figma.png) | 单屏保存方案，6450 K。画框为双屏。 |
| [蓝牙](https://github.com/YuukiAS/Mica-for-Windows/blob/3c991348fe986239592b1df85374b240b1b87ff3/docs/design/pairs/installed-rc2/bluetooth.png) | [MW-011](../design/pairs/MW-011-figma.png) | 已配对，自动回连关闭。保留原有按钮和布局。 |
| [LocalSend](../design/pairs/installed-rc2/localsend.png) | [MT-06](../design/pairs/MT-06-figma.png) | 接收关闭，单独显示接收端，设备码来自临时身份。 |
| [Gemini 导出](../design/pairs/installed-rc2/gemini.png) | [MW-015](../design/pairs/MW-015-figma.png) | 一轮合成对话，无选区，查看选区不可用。未读取个人会话。 |

## 蓝牙策略和自动化测试

非管理员会话运行 `dotnet test src/Mica.slnx -c Release -m:1 --disable-build-servers`，最终 **96/96**，失败 0，跳过 0。打包前 94 项通过，实装后只增补两项测试。冷连测试 34/34，其中新增 10/10。另在原 WPF 工作流中调用绑定命令并检查未持久化。未验证实体按键。

[设置和操作](../../src/README.md#耳机回连)只对所选耳机生效。保守默认、显式开关、单次命令不遗留授权、身份缺失、占用变化、音频未就绪、权限拒绝和 10、30、90、300 秒退避均由模拟后端验证。只有通过检查才可进入 WinRT 服务发现、KS 单次请求和 Core Audio 端点回读。拒绝、超时、取消等原有分类保留。另检查编译后的蓝牙程序集导入和调用引用，未发现服务管理、提权、配对变更或 PnP 写入入口。未请求真实耳机连接，也未改变系统蓝牙服务或设备绑定。

## 资源

两次测试与一次打包均在共享锁内串行运行并释放锁。初始采样及 21:15 至 21:25 的 187 个监测样本中，最低可用内存为 27,820 MiB，连续监测段最低为 31,888 MiB。整机已用空间相对起点的净变化为 C +15.3 MiB、D +1385.6 MiB、G +14.6 MiB。采样峰值增量分别为 +317.3、+1670.4、+301.5 MiB，包含其他任务。
