# 给网页端（ChatGPT / Gemini）的提示词

每条可直接整段粘贴，不依赖仓库访问。结果回传给 Claude 时贴原文或导出的 md。

---

## P1 · 非原生栈能不能做出 Win11 原生观感

我在做一个 Windows 11 托盘小工具：点托盘图标弹出浮层面板，功能是外接双屏 DDC/CI 调亮度、逐屏 gamma/色温、蓝牙耳机一键回连和切换默认音频设备。最看重 Win11 原生观感（Mica/Acrylic 材质、Fluent 控件、动效）。开发机是 Linux，完整构建靠 GitHub Actions Windows runner。以后可能出 macOS 版。

请比较这些方案：WinUI 3；WPF + WPF UI 或 .NET 9 自带 Fluent 主题；Avalonia + FluentAvalonia；Tauri 2 + 前端组件库（Fluent UI React v9、shadcn/ui 等）+ window-vibrancy；Flutter + fluent_ui。

对每个方案给出：
1. 能否开 Mica/Acrylic 材质，怎么开，有没有已知问题；
2. 做"托盘图标 + 无边框弹出浮层"的现成实例或库（失焦自动关、多屏定位），给链接；
3. 安装包体积和常驻内存的大致量级，注明来源；
4. 调 DDC/CI、gamma、蓝牙音频的途径；
5. 能不能在 Linux 上编译、能不能和 macOS 版共用界面代码。

最后给推荐排序和理由。每条结论附来源链接，查不到的写"未查到"，不要猜。中文回答，用表格加短段落。

---

## P2 · 找轮子（附许可证）

同上这个 Windows 托盘工具（双屏 DDC/CI 亮度、逐屏 gamma/色温、蓝牙耳机回连与默认音频设备切换、托盘浮层）。请在 GitHub 等处找可以直接复用或参考的开源项目和库，覆盖：
- DDC/CI 亮度（C#、Rust、C++ 均可），以及笔记本内屏亮度；
- 逐屏 gamma ramp / 色温，含多显示器和 HDR 下的已知坑；
- 蓝牙音频设备重连、默认播放设备切换；
- 托盘图标与弹出浮层（WinUI 3 / WPF / Avalonia / Tauri 各自的）；
- 全局热键、开机自启、单实例。

已知的有 Monitorian、Twinkle Tray、GammaPanelX、bluetooth-audio-switch、EarTrumpet、H.NotifyIcon、WinUIEx，请核实它们的许可证并找更多。

输出一张表：名称 / 链接 / 语言 / 许可证（链接到 LICENSE 原文）/ 最近一次提交时间 / 星数 / 能复用的部分 / 风险。GPL、AGPL 或带附加条款的单独标红，注明"只能参考交互，不能拷代码"。中文回答，每条附链接，查不到的写"未查到"。

---

## P3 · 托盘浮层的设计参照

请找 8–12 个设计得好的 Windows 11 托盘浮层或快速设置面板作为视觉参照（系统自带的音量/网络/快速设置浮层、知名第三方工具、Dribbble/Figma Community 上的概念稿均可）。每个给：截图或页面链接、用了哪些控件、布局要点（宽度、分组、间距、滑块样式）、值得学和不该学的地方。最后总结一份适合"亮度 + 调色 + 耳机"三块功能的浮层布局建议，给 2–3 种排法。中文回答。

---

## P4 · macOS 菜单栏版的轮子

我在做一个 macOS 菜单栏小工具（Swift 原生，MenuBarExtra + Settings）：外接显示器亮度（DDC/CI，Apple Silicon 与 Intel）、逐屏 gamma/色温、蓝牙耳机一键回连和切换默认输出设备。请找可复用或参考的开源项目和库，例如 MonitorControl、Lunar、Ice 等，并找更多：
- Apple Silicon 上 DDC/CI 的实现途径和已知坑（内置 HDMI 口、DisplayLink 等）；
- 逐屏 gamma / 色温（CGSetDisplayTransferByTable 等）与 Night Shift、HDR 的冲突；
- 蓝牙音频重连、切换默认输出设备（CoreAudio、IOBluetooth）；
- 菜单栏弹出面板的 SwiftUI 实现参考。

输出一张表：名称 / 链接 / 许可证（链接到 LICENSE 原文）/ 最近一次提交时间 / 能复用的部分 / 风险。GPL、AGPL 或闭源的单独标出，注明"只能参考交互"。中文回答，每条附链接，查不到的写"未查到"。
