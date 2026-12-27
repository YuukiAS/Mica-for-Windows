# 双屏调色方案与受控恢复

已按 Claude 首轮复审修订并完成隔离验收。CUHK Workstation 依据 `TODO.md` 的「显示与亮度」自取，基线 `origin/main`（`b160b72`），分支 `work/workstation-display-recovery`。仅改 `prototypes/display-recovery/`、本任务及根目录 `STATE.md` 本机小节。与 #3 亮度托盘、#4 耳机模拟器独立，不合入其他分支。

- 采用 [PR #2](https://github.com/YuukiAS/Mica-for-Windows/pull/2) 核准的 C# 与 WPF-UI 4.3.0 演练操作，不决定最终框架。本任务不依赖外部接口。
- 按稳定样例标识应用「图书馆日常」RGB 亮度 / 对比度和伽马。锁定默认关闭。切换显示编号、模拟唤醒、调色重置和缩放变化时，只恢复受影响且可回读的 SDR 设备。保留当前硬件亮度、缩放和另一屏设置。
- 保存应用前两屏实际颜色。关闭调色或发生写入、回读异常后恢复，设备离线时只保留待恢复项，原设备安全返回后继续。拒绝对身份不明、重号、HDR 或不可回读的设备写入。
- 纯逻辑测试及原生 WPF 隐藏窗口验证只使用内存样例。用户在场项为真实 ThinkPad E16 及 18 英寸便携屏的身份、色彩曲线回读与缩放、拔插、唤醒复验。本轮不调用真实显示设备或系统设置。

## 交接

[PR #5](https://github.com/YuukiAS/Mica-for-Windows/pull/5) 首轮复审三项已修。完整 Release 构建零警告零错误，UNIT 15 组恢复逻辑和 REAL_NATIVE 32 项 WPF 检查通过。[原生演练及截图](../prototypes/display-recovery/README.md) 已附，SIMULATED_HOST 范围及 REAL_GATE 见 [STATE](../STATE.md)。

## 首轮复审

- 应用前从同一快照汇总不可用的设备。左屏离线且右屏 HDR 时同时列出两屏，写入次数不变。
- 空闲时保留「尚未应用方案」。锁定后一屏丢失调色、另一屏不可用时，同时报告已恢复和暂停的屏幕。左右两个方向均已验证。
- 原生测试在检查可用性后通过 WPF 自动化接口操作锁定、HDR 和模拟回读异常开关，核对最终状态。五张图均为 754 × 620 DIP、192 DPI 的离屏渲染。另以 754 × 520 DIP 检查滚动。可见窗口及 225% / 250% 跨屏布局仍待真实环境验证。
