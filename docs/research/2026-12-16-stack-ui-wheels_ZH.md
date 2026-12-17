# Mica for Windows / macOS 技术栈、官方 UI 与可借轮子调研

## 覆盖范围

统筹内部核查表 · 2026-12-16（美国东部时间）· 需要统筹定稿。四项问题均有记录，未签发公开正文。

| 输入 | 对应范围 |
|---|---|
| [Windows TODO](../../TODO.md#L5-L78) | 已配对耳机、独立双屏、调色锁定、混合缩放。现有工具仅作对照 |
| macOS [README](https://github.com/YuukiAS/Mica-for-macOS/blob/main/README.md#L7-L38) · [ROADMAP](https://github.com/YuukiAS/Mica-for-macOS/blob/main/ROADMAP.md#L57-L84) | Swift、四模块、按需权限、登录静默、手动打开设置。v1.0 未要求永久菜单栏图标，本次按任务调研菜单栏入口 |
| 两端待办中标注 2026-12-17 的条目 | 互传和配套软件是后续事项，未计入首发模块。见 [Windows](../../TODO.md#L80-L85) 和 [macOS](https://github.com/YuukiAS/Mica-for-macOS/blob/main/ROADMAP.md#L524-L554) |

## 问题 1 · Windows 技术栈

**技术评估首选 C# + WinUI 3（Windows App SDK）**。原生观感优先，系统控件和动效可直接用，显示与蓝牙两条链都有 C# 源码可核对。代价是完整构建依赖 Windows 环境。若必须在 Longleaf 编译桌面项目，优先复核 WPF 方案。

| 维度 | WinUI 3 + C# | WPF + WPF UI + C# | Tauri 2 + WebView2 + Rust |
|---|---|---|---|
| 快速设置观感 | [原生控件](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/)与[隐式过渡](https://learn.microsoft.com/en-us/windows/apps/develop/motion/implicit-transitions)，[系统背景](https://learn.microsoft.com/en-us/windows/apps/develop/ui/system-backdrops)支持两种材质 | [WPF UI](https://wpfui.lepo.co/api/Wpf.Ui.Controls.WindowBackdropType.html) 提供 Mica、Acrylic。滑块模板、焦点态、进出场动画需逐项对照 | [窗口特效](https://v2.tauri.app/reference/config/#effects)支持 Mica、Acrylic。内部圆角、键盘焦点、过渡靠 HTML/CSS，需自行对齐系统 |
| 托盘与硬件 | [Shell_NotifyIconW](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shell_notifyiconw) 或 H.NotifyIcon。C# 可直调下表接口 | 同一套 [.NET 互操作](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/best-practices)，Monitorian 可对照设备枚举 | [托盘](https://v2.tauri.app/learn/system-tray/)可用。Rust 端处理 [Win32/COM](https://github.com/microsoft/windows-rs)，经[命令](https://v2.tauri.app/develop/calling-rust/)回传，需多处理一层异步状态 |
| 包体 | 共享运行时可减小下载。[自包含](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps)须计 Windows App SDK，另计 .NET | [依赖框架发布](https://learn.microsoft.com/en-us/dotnet/core/deploying/)可复用 .NET Desktop Runtime，自包含另带运行时和主题库 | [安装器](https://v2.tauri.app/distribute/windows-installer/)复用 WebView2 时下载引导程序增量 0 MB，离线安装器约增 127 MB，固定版本约增 180 MB |
| 常驻内存核算 | CLR、XAML、窗口及合成资源 | CLR、WPF 渲染和主题资源 | Rust 宿主加 [WebView2 浏览器、渲染及 GPU 子进程](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/process-model)，仅看主进程会漏算 |
| Linux 编译 | 可拆出普通 .NET 逻辑。查不到[官方工具链](https://learn.microsoft.com/en-us/windows/apps/get-started/windows-developer-faq)支持在 Linux 完成 WinUI XAML 和 MSIX 全链的依据 | SDK 风格项目可用 [EnableWindowsTargeting](https://learn.microsoft.com/en-us/dotnet/core/tools/sdk-errors/netsdk1100) 交叉编译，仍需目标包，个别构建任务需 Windows | [NSIS 可交叉构建](https://v2.tauri.app/distribute/windows-installer/#build-windows-apps-on-linux-and-macos)，官方提示测试较少，MSI 需 Windows |
| Windows Actions 截图 | 可尝试下述窗口截图，另可用 [RenderAsync](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.media.imaging.rendertargetbitmap.renderasync) 检查控件 | 同样可截窗口，[RenderTargetBitmap](https://learn.microsoft.com/en-us/dotnet/api/system.windows.media.imaging.rendertargetbitmap) 可查布局 | [WebDriver](https://v2.tauri.app/develop/tests/webdriver/) 可测 WebView 内容，需匹配 Edge 驱动，另截原生外框 |

- **材质与圆角**　按[微软材质用途](https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/materials)，短时托盘浮层对照 Acrylic，持续设置窗口对照 Mica。三栈顶层窗口均须验证[桌面窗口管理器（DWM）圆角](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwm_window_corner_preference)。窗口特效不会自动给出快速设置的布局。
- **测量缺口**　查不到三栈实现同一功能、相同发布配置的包体及常驻内存数据。拟比较同一台 Win11 x64 的 Release 下载量、首次安装增量、登录空闲及开关面板后全进程私有工作集。上表 MB 仅指 WebView2 安装策略的增量。
- **持续集成（CI）边界**　[微软 Actions 示例](https://github.com/microsoft/winappCli/blob/main/docs/ui-automation.md#launch-and-test-in-github-actions)有启动、等待、操作和截图。需可用交互桌面，先验证能截到展开浮层。[标准托管镜像](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)不能保证 Win11 客户端外观。真实材质、双屏锚点、200%／225%／250% 和 225% + 250% 混合缩放仍需 Win11 实机，见 [TODO L64–70](../../TODO.md#L64-L70)。

## 问题 2 · 官方 UI 与实物参照

| 来源 | 可用范围及待核边界 |
|---|---|
| [Fluent 2](https://fluent2.microsoft.design/get-started/design) · [微软 Windows 资源](https://learn.microsoft.com/en-us/windows/apps/design/downloads/) · [Windows UI Kit for Figma](https://aka.ms/WinUI/3.0-figma-toolkit) | Fluent 2 核对色彩、层次和交互状态，Windows Kit 核对桌面控件与间距。查不到可直接复用的完整快速设置面板授权 |
| [Fluent System Icons](https://github.com/microsoft/fluentui-system-icons) · [Windows Community Toolkit](https://github.com/CommunityToolkit/Windows) | 前者取配套尺寸的 Regular / Filled 图形，后者按需补 WinUI 控件。授权见下表，勿把字体文件也视作 MIT，见 [WPF UI 字体说明](https://github.com/lepoco/wpfui#segoe-fluent-icons) |
| [Apple Design Resources](https://developer.apple.com/design/resources/) · [macOS Figma](https://www.figma.com/community/file/1651309434229735362/macos-27) · [Apple 许可 §2](https://developer.apple.com/support/downloads/terms/apple-design-resources/Apple-Design-Resources-License-20230621-English.pdf#page=2) | 仅作相应 Apple 平台产品的界面设计稿。不要把组件库、样机图形拆出放入公开资源包或移植到 Windows |
| [SF Symbols](https://developer.apple.com/sf-symbols/) · [Apple 人机界面指南](https://developer.apple.com/design/human-interface-guidelines/sf-symbols/) | macOS 内按系统符号名调用，逐个查用途、可修改标记与系统版本。禁用于应用图标、Logo 和商标，近似图形也受限。查不到允许跨平台分发整套符号的授权，Windows 不打包 |

| 已查看的上游原图 | 可对照的视觉细节（观察，非冻结规格） |
|---|---|
| [Monitorian](https://raw.githubusercontent.com/emoacht/Monitorian/master/Images/Screenshot_main.png) | 屏名置于各自轨道上方，数值同列，拖动时能横向比较两屏余量 |
| [Twinkle Tray](https://raw.githubusercontent.com/xanderfrangos/twinkle-tray/gh-pages/assets/img/tt-screenshot-w11.jpg) | 托盘只留显示器行和底部动作，型号与通信细节进设置，日常调亮度无需进入详情 |
| [MonitorControl](https://raw.githubusercontent.com/MonitorControl/MonitorControl/main/.github/screenshot.png) | 菜单栏浮层按屏分组，亮度和音量用端点符号区分，偏好窗口独立 |
| [Ice](https://github.com/user-attachments/assets/f1429589-6186-4e1b-8aef-592219d49b9b) | 次要项目在菜单栏下方另成一排，保留原图标识别线索，主栏不必永久扩宽 |
| [EarTrumpet 首帧](https://raw.githubusercontent.com/File-New-Project/EarTrumpet/master/Graphics/hero.gif) | 输出设备标题统领各应用行，静音行降对比，数值保持对齐。附加许可限制，单列为观察项 |

## 问题 3 · 功能轮子与许可证据

日期链接对应默认分支最近提交（UTC，截至 2026-12-16，含文档及合并），不代表最近发版或硬件验证。许可链接指仓库原文。下表“保留声明”指随复制或实质改编部分保留版权及许可全文，依赖分发也收录相应通知。子模块、字体和第三方素材另核。

### Windows

| 仓库 | LICENSE | 最近提交 | 复用边界和源码 |
|---|---|---|---|
| [Monitorian](https://github.com/emoacht/Monitorian) | [MIT](https://github.com/emoacht/Monitorian/blob/master/LICENSE.txt) | [2026-12-14](https://github.com/emoacht/Monitorian/commits/master/) | 保留声明后可借 [MonitorManager](https://github.com/emoacht/Monitorian/blob/master/Source/Monitorian.Core/Models/Monitor/MonitorManager.cs) 的设备实例匹配、WMI 与 DDC 分流 |
| [twinkle-tray](https://github.com/xanderfrangos/twinkle-tray) | [MIT](https://github.com/xanderfrangos/twinkle-tray/blob/master/LICENSE) | [2026-11-25](https://github.com/xanderfrangos/twinkle-tray/commits/master/) | 只参考 [DDC 桥](https://github.com/xanderfrangos/twinkle-tray/tree/master/src/modules/node-ddcci)和多屏联动。Electron 原生模块来源须另核 |
| [GammaPanelX](https://github.com/NiseMonox/GammaPanelX) | [MIT](https://github.com/NiseMonox/GammaPanelX/blob/main/LICENSE) | [2026-07-14](https://github.com/NiseMonox/GammaPanelX/commits/main/) | 保留声明后可借 [分屏读写](https://github.com/NiseMonox/GammaPanelX/blob/main/src/MonitorService.cs#L111-L155)和 [RGB 曲线](https://github.com/NiseMonox/GammaPanelX/blob/main/src/GammaMath.cs)，逐屏核对基线 |
| [gamma-hotkey](https://github.com/MrNogre/gamma-hotkey) | [MIT](https://github.com/MrNogre/gamma-hotkey/blob/main/LICENSE) | [2026-10-14](https://github.com/MrNogre/gamma-hotkey/commits/main/) | 保留声明后可借 [GammaController](https://github.com/MrNogre/gamma-hotkey/blob/main/GammaHotkey/GammaController.cs) 的原曲线与最后写入值管理。[唤醒后回到基线](https://github.com/MrNogre/gamma-hotkey/blob/main/README.md#L48-L53)，仍需另做锁定恢复 |
| [screen-dimmer-win](https://github.com/jansenmtan/screen-dimmer-win) | [MIT](https://github.com/jansenmtan/screen-dimmer-win/blob/main/LICENSE) | [2026-09-10](https://github.com/jansenmtan/screen-dimmer-win/commits/main/) | 只参考 [事件触发和回读修复](https://github.com/jansenmtan/screen-dimmer-win/blob/main/screen-dimmer-win.py#L217-L240)及 2 秒兜底。GetDC(None) 面向桌面，退出写恒等曲线，不符合逐屏恢复契约 |
| [LumiShift](https://github.com/SummerRay160/LumiShift) | [🔴 GPL v2](https://github.com/SummerRay160/LumiShift/blob/main/LICENSE) | [2026-11-21](https://github.com/SummerRay160/LumiShift/commits/main/) | 只参考冷暖与 RGB 两级入口。对照 [TODO 记录](../../TODO.md#L74-L78) 的双屏误判，不移植识别代码 |
| [bluetooth-audio-switch](https://github.com/chrispoulter/bluetooth-audio-switch) | [MIT](https://github.com/chrispoulter/bluetooth-audio-switch/blob/main/LICENSE) | [2026-11-13](https://github.com/chrispoulter/bluetooth-audio-switch/commits/main/) | 保留声明后可借 [BluetoothAudioService](https://github.com/chrispoulter/bluetooth-audio-switch/blob/main/src/BluetoothAudioSwitch/Bluetooth/BluetoothAudioService.cs#L105-L160) 的过滤器定位、IKsControl 和 GET 请求，按容器 ID 关联端点 |
| [EarTrumpet](https://github.com/File-New-Project/EarTrumpet) | [⚠️ MIT 文本附主体排除条款](https://github.com/File-New-Project/EarTrumpet/blob/master/LICENSE) | [2026-12-13](https://github.com/File-New-Project/EarTrumpet/commits/master/) | 仅观察。原文在 MIT 前列出三家 Excluded Entities，明确排除复制、分发及衍生权 |

| 设备路径 | 核查结果与实机缺口 |
|---|---|
| 内屏背光、外屏显示数据通道（DDC/CI） | 内屏查 [WmiSetBrightness](https://learn.microsoft.com/en-us/windows/win32/wmicoreprov/wmisetbrightness-method-in-class-wmimonitorbrightnessmethods)，外屏按物理句柄[写入](https://learn.microsoft.com/en-us/windows/win32/api/highlevelmonitorconfigurationapi/nf-highlevelmonitorconfigurationapi-setmonitorbrightness)和[回读](https://learn.microsoft.com/en-us/windows/win32/api/highlevelmonitorconfigurationapi/nf-highlevelmonitorconfigurationapi-getmonitorbrightness)。微软提示部分设备不完整实现 MCCS。须确认另一屏未变化，软件调暗单列 |
| 伽马查找表（gamma ramp） | [SetDeviceGammaRamp](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-setdevicegammaramp) 可能返回 TRUE 却未生效，显示变化或其他程序可覆盖，HDR 行为未定义。查不到覆盖指定缩放场景的成品验证。SDR 下记录各屏原值、目标及上次有效回读，锁定时在显示变化后重新匹配设备并用 [GetDeviceGammaRamp](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-getdevicegammaramp) 检查，仅对确认重置的屏重施并复读。未知外部改动避免反复争写。关闭锁定停止修复，关闭调色恢复原值，按 [L66–69](../../TODO.md#L66-L69) 核对缩放和背光 |
| 蓝牙音频 | [KSPROPERTY_ONESHOT_RECONNECT](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect) 是 Filter 上无值 GET。微软原文 “does not necessarily mean that the attempt was successful”。[实机判据](../../TODO.md#L7-L22) 包括手机仍连接、暂停手机后电脑可播放、手动断开暂停、锁屏停试及离线退避。查不到仅靠该请求识别耳机另一槽占用的依据 |

### 共用技术选项与 Windows UI 依赖

| 仓库 | LICENSE | 最近提交 | 复用边界 |
|---|---|---|---|
| [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) | [MIT](https://github.com/HavenDV/H.NotifyIcon/blob/master/LICENSE.md) | [2026-11-09](https://github.com/HavenDV/H.NotifyIcon/commits/master/) | 可直接依赖对应 WinUI / WPF 包处理托盘生命周期，面板定位另测 |
| [CsWin32](https://github.com/microsoft/CsWin32) | [MIT](https://github.com/microsoft/CsWin32/blob/main/LICENSE) | [2026-12-13](https://github.com/microsoft/CsWin32/commits/main/) | 可直接依赖 Win32 绑定生成器。WMI 和音频 COM 接口覆盖须逐项核对 |
| [wpfui](https://github.com/lepoco/wpfui) | [MIT](https://github.com/lepoco/wpfui/blob/main/LICENSE) | [2026-11-17](https://github.com/lepoco/wpfui/commits/main/) | 选 WPF 时可直接依赖主题及控件包 |
| [fluentui-system-icons](https://github.com/microsoft/fluentui-system-icons) | [MIT](https://github.com/microsoft/fluentui-system-icons/blob/main/LICENSE) | [2026-12-14](https://github.com/microsoft/fluentui-system-icons/commits/main/) | 选用图形，保留声明 |
| [Windows Community Toolkit](https://github.com/CommunityToolkit/Windows) | [MIT](https://github.com/CommunityToolkit/Windows/blob/main/License.md) | [2026-12-15](https://github.com/CommunityToolkit/Windows/commits/main/) | 按目标框架直接依赖所需控件包 |
| [windows-rs](https://github.com/microsoft/windows-rs) | [MIT](https://github.com/microsoft/windows-rs/blob/master/license-mit) 或 [Apache 2.0](https://github.com/microsoft/windows-rs/blob/master/license-apache-2.0) | [2026-12-15](https://github.com/microsoft/windows-rs/commits/master/) | Rust 备选可直接依赖 [windows crate](https://github.com/microsoft/windows-rs/blob/master/crates/libs/windows/Cargo.toml)，二选一并履行相应许可 |

### macOS

[SwiftUI MenuBarExtra](https://developer.apple.com/documentation/swiftui/menubarextra) 可承担菜单栏入口，[Settings](https://developer.apple.com/documentation/swiftui/settings) 对应极简设置窗口。按 [ROADMAP L239–262](https://github.com/YuukiAS/Mica-for-macOS/blob/main/ROADMAP.md#L239-L262) 保留主进程与嵌入式 Finder Sync 扩展边界。以下只对照能力，不启动 UI/Xcode 阶段。

| 仓库 | LICENSE | 最近提交 | 模块及复用边界 |
|---|---|---|---|
| [hammerspoon](https://github.com/Hammerspoon/hammerspoon) | [MIT](https://github.com/Hammerspoon/hammerspoon/blob/master/LICENSE) | [2026-11-22](https://github.com/Hammerspoon/hammerspoon/commits/master/) | Ctrl Wheel 参考 [event tap](https://github.com/Hammerspoon/hammerspoon/blob/master/extensions/eventtap/libeventtap.m#L217)，保留现有阈值、惯性过滤和前台复查。Auto Quit 参考 [窗口事件分类](https://github.com/Hammerspoon/hammerspoon/blob/master/extensions/window/window_filter.lua#L793-L795)，不引入脚本宿主 |
| [NoBadge](https://github.com/YuukiAS/NoBadge) | [MIT](https://github.com/YuukiAS/NoBadge/blob/main/LICENSE) | [2026-11-02](https://github.com/YuukiAS/NoBadge/commits/main/) | NoBadge 沿用本地 legacy/nobadge-core，保留声明。只迁移 Focus 解码、兼容检查、角标恢复日志和恢复逻辑 |
| [ClickMate](https://github.com/YuukiAS/ClickMate) | [MIT](https://github.com/YuukiAS/ClickMate/blob/main/LICENSE) | [2026-10-19](https://github.com/YuukiAS/ClickMate/commits/main/) | ClickMate 沿用本地 legacy/clickmate-core，保留声明。Finder 操作、剪切、截图分开授权，核对已验证构建，勿以默认分支替代 |
| [MonitorControl](https://github.com/MonitorControl/MonitorControl) | [MIT](https://github.com/MonitorControl/MonitorControl/blob/main/License.txt) | [2026-10-14](https://github.com/MonitorControl/MonitorControl/commits/main/) | 只参考 [Apple Silicon DDC](https://github.com/MonitorControl/MonitorControl/blob/main/MonitorControl/Support/Arm64DDC.swift)、硬件与软件调暗分流。端口支持有差异，不新增首发模块 |
| [Ice](https://github.com/jordanbaird/Ice) | [🔴 GPL v3](https://github.com/jordanbaird/Ice/blob/main/LICENSE) | [2025-09-20](https://github.com/jordanbaird/Ice/commits/main/) | 只参考菜单栏收纳交互，不引入实现或图标 |

- [Ctrl Wheel 与 Auto Quit 行为](https://github.com/YuukiAS/Mica-for-macOS/blob/main/ROADMAP.md#L120-L181) 以本地已验证策略为准。Auto Quit 需同一进程先有真实窗口，末窗关闭约 600 ms 后复查，忽略隐藏、最小化和空间切换，仅请求正常退出。
- [NoBadge 与 ClickMate 迁移约束](https://github.com/YuukiAS/Mica-for-macOS/blob/main/ROADMAP.md#L183-L237) 与两份本地 LICENSE 已对照。独立应用更新、购买和登录逻辑不随核心迁入。
- **🔴 GPL 风险**　[GPL v2 §§2–3](https://github.com/SummerRay160/LumiShift/blob/main/LICENSE) 和 [GPL v3 §§5–6](https://github.com/jordanbaird/Ice/blob/main/LICENSE) 下，若复制或链接形成受覆盖的组合程序并分发，通常须按相应 GPL 授权整体并履行对应源码提供义务。公开仓库本身不能替代这些义务。保持宽松许可选择时只研究行为、独立实现，具体组合另审。

## 问题 4 · 页码/文件与证据

公开前人工复核位置。写入前 Windows 1/1、macOS 78/78 个跟踪文件做文本模式检索，复核命中上下文，范围为当前工作树，不含历史。仅列类别与行号，不复述个人值。

| 类别 | 仓库 | 文件与行号 |
|---|---|---|
| 个人耳机与连接习惯 | Windows | TODO.md:7–9,20 |
| 工位、设备组合、屏幕参数及实测经历 | Windows | TODO.md:28–43,49–54,60,64,67–68,76,78 |
| 本机部署与内部基础设施引用 | macOS | README.md:53–55 · AGENTS.md:91,118,130–135,188 · ROADMAP.md:43–55,124,187–190,204–209,434–436,482,507–508,554 |
| 本机迁移与输入环境 | macOS | ROADMAP.md:222,487 · legacy/ctrl-wheel/MIGRATION_SOURCE.md:3–7 · legacy/clickmate-core/MIGRATION_SOURCE.md:3–6 · legacy/nobadge-core/MIGRATION_SOURCE.md:3–6 |
| 应用与专注模式组合 | macOS | AGENTS.md:87 · ROADMAP.md:192,396,450,480 · docs/CORE_CONTRACT.md:56 |
| 同一配置在源码和测试中的副本 | macOS | Sources/MicaCore/NoBadge/NoBadgeModels.swift:37–44 · Tests/MicaCoreTests/NoBadgeClickMateTests.swift:7–10 · Tests/MicaCoreTests/PreferencesTests.swift:10,63–64 |
| 本轮内部报告的本机用户目录 | Windows | docs/research/2026-12-16-stack-ui-wheels_ZH.md:120–122 |

## 未完成项

- 需要统筹定稿。当前仅内部调研证据，未取得冻结正文与 Claude 成品复核。未改源码、提交或发布。
- 尚无同口径资源测量、Actions 实跑或目标硬件回归证据。候选项目的根许可核查不涵盖后续实际选入的全部传递依赖。
- GitHub API 对 screen-dimmer-win 提交查询返回 “API rate limit exceeded”，日期由[默认分支 Atom 记录](https://github.com/jansenmtan/screen-dimmer-win/commits/main.atom)核对。
- 两套 Figma 链接取自官方资源页。Windows Kit 跳转后自动访问返回 HTTP 403，未进入 Figma 画布核对组件。

### 实读 SKILL.md

- `/users/a/e/aereinh/.codex/plugins/cache/yuukias-ai-skills/verified-execution/1.2/skills/workspace-boundaries/SKILL.md`
- `/users/a/e/aereinh/.codex/plugins/cache/yuukias-ai-skills/verified-execution/1.2/skills/safe-changes/SKILL.md`
- `/users/a/e/aereinh/.codex/plugins/cache/yuukias-ai-skills/verified-execution/1.2/skills/completion-status/SKILL.md`
