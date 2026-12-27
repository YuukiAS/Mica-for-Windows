# W1 · 双屏亮度托盘浮层对比

- 实现及隔离验收完成，已处理首轮反馈，待复核，CUHK Workstation，基于 `origin/main` 的 `b160b72`。分支 `work/workstation-brightness-flyouts`。
- 依据 `TODO.md` 的「显示与亮度」、[PR #2](https://github.com/YuukiAS/Mica-for-Windows/pull/2) 的 D-MICA-WIN-002 与选型表。无已分配任务，无外部契约依赖。只改 `prototypes/brightness/`、本任务及 `STATE.md` 本机小节。
- 一次点击托盘入口，分别以 WinUI 3 和 WPF Fluent 展示同一组亮度滑块。初值取「图书馆日常」，只在内存中模拟两块屏幕。默认独立，显式联动后一起调节，可以复原。隐藏后重新打开应保留当前值，Esc 和失焦收起，提供明确的退出入口。
- 验收两套非打包 x64 EXE 的构建、原生控件操作和脱敏画面。自动检查不得注册托盘图标、占用前台、操作真实屏幕或改动设置。另测缩放与工作区定位的几何边界。
- 用户在场项（待验）包括真实托盘和溢出区、混合缩放下的焦点与窗口位置、睡眠唤醒、首开与热开表现。硬件亮度读写与调色另立任务，本轮不接入。

## 交接

- [PR #3](https://github.com/YuukiAS/Mica-for-Windows/pull/3) 已处理首轮反馈，待复核。两套入口及复现命令见 [操作说明](../prototypes/brightness/README.md)。未合并、未发布、未决定最终框架。
- Windows 11 上 Release 均编译成功。REAL_NATIVE 各验证 11 个原生控件状态与完整布局，FIXTURE 只使用模拟亮度值，UNIT 验证 19 个工作区定位用例及 7 个托盘判定。托盘、焦点和混合缩放仍为 REAL_GATE，详见 [STATE](../STATE.md) 的用户统一处理。

## 首轮复审修订

已处理 [Claude 六项反馈](https://github.com/YuukiAS/Mica-for-Windows/pull/3#issuecomment-8128674752)。两端置顶，WinUI 保留原生边框。再点图标收起，失焦后抑制重复打开。修复 WPF 滑轨颜色、透明按钮边框和零 DPI 兜底。隐藏窗口仅核对收起事件和设置，未验证真实显隐切换或桌面合成。
