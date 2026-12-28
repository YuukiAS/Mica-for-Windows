# Mica for Windows：界面与技术栈方案（草案，2026-12-17）

## 1. 要做什么
托盘常驻小工具，点图标弹出一个浮层面板，三块功能：
- 双屏亮度（DDC/CI，外接屏；笔记本内屏走 WMI）
- 逐屏调色（gamma / 色温，按显示器分别存）
- 蓝牙耳机一键回连、切换默认音频设备

约束：用户最看重 Win11 原生观感；开发机是 Linux 集群，完整构建与截图靠 GitHub Actions Windows runner；macOS 版目前是 Swift 原生，独立维护。

## 2. 现状结论
- 12-16 调研推荐 C# + WinUI 3，WPF + WPF UI 退路。
- 12-17 OpenAI 第二意见同意 WinUI 3，补两点：WinUI 3 做无边框托盘浮层（失焦关闭、焦点归还、多屏定位）成本被低估；.NET 9 起 WPF 自带 Fluent 主题，WPF 观感差距可能被高估。
- 用户 12-17：不一定全原生，组件库和轮子再找找。

## 3. 候选栈（待网页端调研补证据）

| 方案 | 观感 | 托盘浮层 | 硬件调用 | Linux 上能编 | 与 macOS 共用 UI |
|---|---|---|---|---|---|
| A. WinUI 3（+ WinUIEx、H.NotifyIcon、Community Toolkit） | 最原生 | 要自己处理 | C# P/Invoke | 只能编逻辑层 | 否 |
| B. WPF + WPF UI / .NET 9 Fluent | 接近 | 成熟 | 同 A | 可（EnableWindowsTargeting） | 否 |
| C. Avalonia + FluentAvalonia | 仿 Fluent，可开 Mica | 可 | 同 A | 可 | 可 |
| D. Tauri 2 + Web UI（Fluent UI React v9 或 shadcn/ui）+ window-vibrancy | 取决于前端，可开 Mica | 有托盘 API | Rust crate 或 C# sidecar | 部分 | 可 |
| E. Flutter（fluent_ui / macos_ui） | 仿 | 靠插件 | 平台通道 | 部分 | 可 |

Electron 体积和内存对托盘小工具偏重，不列入首选，只作交互参照（如 Twinkle Tray）。

## 4. 决策方式
1. 网页端按第 6 节提示词补证据：各方案的托盘浮层实例、Mica 材质支持、包体积/内存、许可证。
2. 选两个方案各做一个最小托盘浮层原型（只放一个亮度滑块），Actions 出安装包，Win11 实机看：观感、弹出速度、失焦关闭、双屏定位、内存。
3. 实机看完再定栈，写入 DECISIONS.md。

## 5. 轮子清单（已知 + 待找）
- 亮度：Monitorian（MIT，C#）；Twinkle Tray（Electron，许可证待核实）；Rust `ddc-hi`（待核实）
- 调色：GammaPanelX（MIT，用户在用）
- 耳机：bluetooth-audio-switch（MIT）；默认音频设备切换库（待找）
- 托盘/窗口：H.NotifyIcon、WinUIEx（待核实许可证与 WinUI 3 兼容性）
- 不能拷代码：LumiShift（GPL-2）、Ice（GPL-3）；EarTrumpet 只观察（许可证附加条款）

## 6. 网页端提示词
见同目录 `2026-12-17-web-prompts_ZH.md`。
