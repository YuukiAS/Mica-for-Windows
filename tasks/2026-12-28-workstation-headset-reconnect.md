# 蓝牙回连 · 模拟状态与手动暂停

已实现，隔离测试通过，已处理首轮反馈，待复核。CUHK Workstation 自取 `TODO.md` 的蓝牙与音频任务，基线 `origin/main`（`b160b72`），分支 `work/workstation-headset-reconnect`。#1 至 #3 无复审待办，未合入。只改 `prototypes/headset/`、本文件及 `STATE.md` 本机小节。

- 技术依据为 [PR #2](https://github.com/YuukiAS/Mica-for-Windows/pull/2) 中 C#、WPF-UI 4.3.0 与连接受理、播放就绪两阶段。WPF 仅作为本次交互验证工具，不决定最终框架。不引入硬件依赖，没有外部契约。
- 验收默认关闭、只对选定且已配对的样例生效、手机已连且空一位才允许补连、双槽忙或余量未知停止请求。登录、解锁、唤醒后评估，锁定和闲置暂停，失败有上限地退避，手动断开保留暂停期，关闭后拒绝过时回执。
- Windows 原生界面运行于隔离样例。确定性测试驱动虚拟时钟，隐藏窗口验证实际控件，不枚举或连接真实设备，不改变系统会话、音频和电源状态。
- 用户在场项（待验）为 Sony WH-1000XM4 配对、手机连接保留、双槽占用判定、真实驱动受理和播放就绪、实测暂停及重试时间。

## 交接

[PR #4](https://github.com/YuukiAS/Mica-for-Windows/pull/4) 已处理首轮反馈，待复核。Release 完整构建零警告零错误，UNIT 覆盖 16 组策略测试，REAL_NATIVE 31 个原生 WPF 状态通过。[使用说明及截图](../prototypes/headset/README.md) 可复现。未接真实驱动，SIMULATED_HOST 与 REAL_GATE 的边界见 [STATE](../STATE.md)。

## 首轮复审修订

在原分支处理 Claude 的四项反馈。确认主动重连后解除手动暂停，唤醒时按原超时点计算退避，缺少目标快照时仍结算匹配的回执。当前耳机单独计数，超时提示指明本次隐藏验证进程。已补策略和原生回归检查，未接入真实蓝牙。
