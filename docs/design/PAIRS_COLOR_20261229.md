# 托盘调色与方案对照

[MF-P2-R1 确认页](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=14-2)的六个状态均已通过独立非作者视觉复审，待用户审图。每张 PNG 为 380 × 540，最大 31,357 字节。点击图片可查看原尺寸。

桌面会话 1 通过 `schtasks /IT` 运行正式 WPF 控件，在专用测试窗口中经 UI Automation 调用托盘面板入口，按 96 DPI 导出面板。中列用模拟设备复现画框，右列用本机 Dell S2719DGF 单屏和正式 Windows 后端。未替换用户已安装的版本。截图只含面板，不含桌面、路径或设备序列号。

## [MW-006 单屏调节](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-165)

读回 46% 背光，软件色温 6200 K。Dell 无硬件读数，原位置提供软件调暗。

| Figma | WPF 双屏模拟 | Dell 实屏 |
| --- | --- | --- |
| ![MW-006 确认稿](pairs/MW-006-figma.png) | ![MW-006 同态对照](pairs/MW-006-impl.png) | ![MW-006 单屏](pairs/MW-006-native.png) |

## [MW-007 高级调色](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-208)

绿色通道获得焦点，右上角标明未应用。点 RGB 切换亮度与对比度。Dell 预览前为 6450 K。

| Figma | WPF 双屏模拟 | Dell 实屏 |
| --- | --- | --- |
| ![MW-007 确认稿](pairs/MW-007-figma.png) | ![MW-007 同态对照](pairs/MW-007-impl.png) | ![MW-007 单屏](pairs/MW-007-native.png) |

## [MW-008 保存方案](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-264)

双屏保存色温、通道和 Gamma，方案不写背光。Dell 使用隔离方案名，蓝框表示正在输入。

| Figma | WPF 双屏模拟 | Dell 实屏 |
| --- | --- | --- |
| ![MW-008 确认稿](pairs/MW-008-figma.png) | ![MW-008 同态对照](pairs/MW-008-impl.png) | ![MW-008 单屏](pairs/MW-008-native.png) |

## [MW-009 部分应用失败](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-301)

左屏拒写，保留原值。右屏已应用 5800 K，可回退至应用前的 6200 K。

| Figma | WPF 双屏模拟 | Dell 实屏 |
| --- | --- | --- |
| ![MW-009 确认稿](pairs/MW-009-figma.png) | ![MW-009 同态对照](pairs/MW-009-impl.png) | 本机没有第二块屏幕 |

## [MW-009R 回退右屏](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-2541)

回退只改右屏色彩，背光仍为 46% 和 68%。反馈结束后恢复常规联动入口。

| Figma | WPF 双屏模拟 | Dell 实屏 |
| --- | --- | --- |
| ![MW-009R 确认稿](pairs/MW-009R-figma.png) | ![MW-009R 同态对照](pairs/MW-009R-impl.png) | 本机没有第二块屏幕 |

## [MW-021 缩放与调色](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-654)

模拟右屏从 225% 改为 250%，锁定关闭时提供手动恢复。Dell 只验证当前 100% 及锁定设置，未改系统缩放。

| Figma | WPF 双屏模拟 | Dell 实屏 |
| --- | --- | --- |
| ![MW-021 确认稿](pairs/MW-021-figma.png) | ![MW-021 同态对照](pairs/MW-021-impl.png) | ![MW-021 单屏](pairs/MW-021-native.png) |

## 行为与边界

- 复用 MW-004 的「调色」「使用软件调暗」「查看预设」。硬件背光仍由 MW-004 调节。MW-006 显示读数，MW-007 复用三行 RGB 控件切换亮度与对比度。保留全部确认操作，去掉这些入口的占位反馈。「识别屏幕」维持原状。
- 「图书馆日常」的通道亮度与对比度、Gamma 取自 TODO.md，6200 K 和 5800 K 取自 MW-008。外屏 32% 与内屏 58% 是硬件参考值，未写入方案。保存后绑定实际设备标识。色温是软件近似值，设备回读确认曲线，未使用色度计。
- **REAL_NATIVE** 单屏可读原始曲线，硬件背光不可读。预览前独立备份 3 × 256 点，试验仅允许原值与 6450 K。结束预览、关闭调色和带已应用方案退出分别恢复全部 768 点。外层保护进程确认原值，未调用兜底写入。预设在隔离目录落盘并经「查看预设」重新应用。
- **SIMULATED_HOST** 两屏同态、左屏失败和重试、右屏回退、缩放后自动与手动恢复。**REAL_GATE** ThinkPad E16 与便携屏 DDC/CI、实际双屏缩放、拔插和唤醒。未改系统设置，未做安装升级或强制结束进程测试。

## 独立非作者复审

初审要求修正「未应用」偏淡、名称框多余箭头与边框、失败后果、回退页脚及缩放复验说明。修正后复审通过 6/6，另看了四张 Dell 实拍，未见敏感信息、遮挡或截断。标题和按钮字重较轻，部分间距约差 1 到 4 像素。单屏复验说明在「硬件亮度」中间换行。审查范围为静态画面，不替代硬件验收或用户审图。

<details>
<summary>非作者逐图回执</summary>

```text
DESIGN-REVIEW: {"files":["src/Mica.App/ColorEditor.xaml","src/Mica.App/ColorEditor.xaml.cs","src/Mica.App/Tracks.xaml"],"actual":"D:/Builds/Mica-for-Windows/shots/pairs/MW-006-impl.png","reference":"D:/Builds/Mica-for-Windows/shots/pairs/MW-006-figma.png","verdict":"PASS"}
DESIGN-REVIEW: {"files":["src/Mica.App/ColorEditor.xaml","src/Mica.App/ColorEditor.xaml.cs","src/Mica.App/Tracks.xaml"],"actual":"D:/Builds/Mica-for-Windows/shots/pairs/MW-007-impl.png","reference":"D:/Builds/Mica-for-Windows/shots/pairs/MW-007-figma.png","verdict":"PASS"}
DESIGN-REVIEW: {"files":["src/Mica.App/ColorEditor.xaml","src/Mica.App/ColorEditor.xaml.cs"],"actual":"D:/Builds/Mica-for-Windows/shots/pairs/MW-008-impl.png","reference":"D:/Builds/Mica-for-Windows/shots/pairs/MW-008-figma.png","verdict":"PASS"}
DESIGN-REVIEW: {"files":["src/Mica.App/ColorEditor.xaml","src/Mica.App/ColorEditor.xaml.cs"],"actual":"D:/Builds/Mica-for-Windows/shots/pairs/MW-009-impl.png","reference":"D:/Builds/Mica-for-Windows/shots/pairs/MW-009-figma.png","verdict":"PASS"}
DESIGN-REVIEW: {"files":["src/Mica.App/Panel.xaml","src/Mica.App/Panel.xaml.cs","src/Mica.App/DisplayCard.xaml","src/Mica.App/Tracks.xaml","src/Mica.App/App.xaml.cs"],"actual":"D:/Builds/Mica-for-Windows/shots/pairs/MW-009R-impl.png","reference":"D:/Builds/Mica-for-Windows/shots/pairs/MW-009R-figma.png","verdict":"PASS"}
DESIGN-REVIEW: {"files":["src/Mica.App/ColorEditor.xaml","src/Mica.App/ColorEditor.xaml.cs","src/Mica.App/App.xaml.cs"],"actual":"D:/Builds/Mica-for-Windows/shots/pairs/MW-021-impl.png","reference":"D:/Builds/Mica-for-Windows/shots/pairs/MW-021-figma.png","verdict":"PASS"}
```

</details>
