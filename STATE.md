## CUHK Workstation

### 2026-12-28 · 耳机回连模拟

[任务](tasks/2026-12-28-workstation-headset-reconnect.md) · [复现与截图](prototypes/headset/README.md) · `work/workstation-headset-reconnect` · [PR #4](https://github.com/YuukiAS/Mica-for-Windows/pull/4) 待复审。基线 `origin/main` 的 `b160b72`。本次独立于 [PR #3](https://github.com/YuukiAS/Mica-for-Windows/pull/3)，两者均从没有 STATE 的基线开始，统筹合入时保留本机两条交接。

- 只模拟已选配对耳机。可用位置不明或双槽占用时不请求，手动断开与意外掉线分开处理，切换同型号设备后保留各自的状态。受理、已连接及声音就绪分开显示。模拟的单次请求不调用真实驱动。
- Windows 11 x64，.NET SDK 10.0.405。Release 完整构建 0 警告、0 错误。UNIT 通过 12 组策略测试，含 540 种初始组合。REAL_NATIVE 以隐藏窗口驱动 WPF EXE，通过 24 个界面状态检查，复核两张控件截图。
- SIMULATED_HOST。耳机、手机、驱动、电脑会话及时间使用内存样例。未枚举或控制蓝牙、音频、会话及电源。下一步由 Claude 只读复审，真实设备部分按下节补验。

### 用户统一处理

- REAL_GATE，待验。需用户在场提供已配对、启用双设备连接的 Sony WH-1000XM4 及手机。先验证 Windows 能否无干扰地识别空位和主动断开，再决定是否接入驱动。若不能可靠判断余量，保持不发起请求。覆盖手机先连、电脑先连、两槽皆满，确认不会抢占原连接。
- REAL_GATE，待验。真实驱动路径另立任务。由用户确认测试窗口后，再测受理、音频输出可用、手机暂停后电脑实际出声、锁屏解锁及睡眠恢复。根据结果决定暂停和退避时长，本次 15 分钟等参数均为样例。

### 资源

主仓 `D:\Code\Mica-for-Windows`，工作树 `D:\Code\wt\Mica-for-Windows\headset-reconnect`，缓存与产物 `D:\Builds\Mica-for-Windows`。三处同卷。复用 W1 便携 SDK 及包缓存，本次 `headset` 输出约 7.46 MiB。整机构建锁按队列逐次释放。

| 卷 | 开工已用 / 可用 GiB | 03:41 已用 / 可用 GiB | 整机已用增量 GiB |
| --- | --- | --- | --- |
| C | 245.52 / 705.34 | 245.30 / 705.56 | −0.22 |
| D | 445.82 / 507.92 | 445.83 / 507.91 | +0.01 |
| G | 280.79 / 670.07 | 280.58 / 670.28 | −0.21 |

整机可用内存 32.99 → 36.97 GiB，两次采样已用峰值约 30.70 GiB。磁盘变化包含其他项目。

### DA 观察

切换同型号设备曾沿用另一副耳机的连接位。已按模拟设备标识隔离并新增两个原生状态检查，回到原设备时仍显示其连接位及声音状态。归属本项目。
