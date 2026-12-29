# 耳机回连与双设备占用

[MF-P2-R1 确认画框](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=14-2)与 Windows 桌面会话 1 的 WPF 实现逐态对照。左列为 Figma 原图，右列是 96 DPI 下显示的正式托盘面板，均为 380 × 540 PNG。点击可查看原尺寸。

## 如何读图

用普通权限的 `schtasks /IT` 任务运行 Release 测试宿主。UI Automation 从托盘面板的「耳机回连」进入，点「仅连接本次」、启用自动回连、手动断开、检查占用。五屏滚动高度均为零。只导出可见面板的 WPF 渲染结果。设备、声音和占用为模拟数据，使用确认稿中的公开型号，不含桌面、地址、个人设备名或本机路径。

### [MW-011 选择已配对耳机](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-388)

| Figma | Windows 面板 |
| --- | --- |
| ![MW-011 确认画框](pairs/MW-011-figma.png) | ![MW-011 桌面模拟](pairs/MW-011-impl.png) |

### [MW-011C 仅连接本次](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=17-489)

| Figma | Windows 面板 |
| --- | --- |
| ![MW-011C 确认画框](pairs/MW-011C-figma.png) | ![MW-011C 桌面模拟](pairs/MW-011C-impl.png) |

### [MW-012 连接成功与输出](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-419)

| Figma | Windows 面板 |
| --- | --- |
| ![MW-012 确认画框](pairs/MW-012-figma.png) | ![MW-012 桌面模拟](pairs/MW-012-impl.png) |

### [MW-013 手动断开暂停](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-458)

| Figma | Windows 面板 |
| --- | --- |
| ![MW-013 确认画框](pairs/MW-013-figma.png) | ![MW-013 桌面模拟](pairs/MW-013-impl.png) |

### [MW-014 占用未知或满载](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-490)

| Figma | Windows 面板 |
| --- | --- |
| ![MW-014 确认画框](pairs/MW-014-figma.png) | ![MW-014 桌面模拟](pairs/MW-014-impl.png) |

MW-011C 与 MW-012 的区别是是否继续自动回连。MW-014 展示未知占用，另用满载输入检查拒绝逻辑。复查、返回、恢复、关闭、改选设备也经过桌面操作测试。

## 复审范围

独立非作者逐张静态对照。首轮 4/5，MW-014 标题与图标的告警色被拦下。恢复为确认稿的 `#963E08` 并在桌面重拍后，最终 **5/5 通过**。用户审图仍待确认。

| 画面 | 非作者终审 |
| --- | --- |
| MW-011 | 通过。配对、自动关闭和单次连接层级清楚。 |
| MW-011C | 通过。输出与启用入口对应关闭状态。 |
| MW-012 | 通过。已开启与关闭入口同步。 |
| MW-013 | 通过。暂停原因、保留配对与恢复操作完整。 |
| MW-014 | 通过。告警色已修正，未知、未核实和暂不连接都可见。 |

标题和右侧状态略粗，正文及按钮字形略细，部分分隔线约高 1 像素。没有发现文字遮挡、裁切或隐私信息。复审建议后续区分占用未知和确实满载时的提示。本次保留确认稿的“先在其他设备上断开一个连接，再检查。”。静态复审不涵盖设备菜单、托盘主页、实际蓝牙行为和其他缩放比例。

## 硬件验证范围

真实 Sony WH-1000XM4 双设备切换为 `REAL_GATE`。本机完全断开时无法据此确认远端有空位。当前 Windows 实现仅对已有本机蓝牙链路的耳机补连音频，不能从这些截图推断手机先连后的自动接入已经可用。切回扬声器会打开 Windows 声音设置，由用户选择输出。
