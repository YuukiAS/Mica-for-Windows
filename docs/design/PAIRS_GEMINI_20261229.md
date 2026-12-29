# Gemini 导出与高亮对照

[MF-P2-R1 Windows 画框](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=14-2)和实机图均为 380 × 540。Windows 桌面会话 1 以普通用户运行交互式计划任务，使用 96 DPI 的 WPF 窗口。测试通过按钮自动化接口操作正式控件，直接渲染已显示窗口的内容，不截取桌面。示例均为合成数据。

| 画框 | Figma 确认稿 | Windows 窗口 | 非作者静态复审 |
| --- | --- | --- | --- |
| [MW-015](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-522) | ![确认稿 MW-015](pairs/MW-015-figma.png) | ![Windows MW-015](pairs/MW-015-actual.png) | PASS　会话、8 轮、PDF 和已勾选的高亮可见。 |
| [MW-016](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-559) | ![确认稿 MW-016](pairs/MW-016-figma.png) | ![Windows MW-016](pairs/MW-016-actual.png) | PASS　第 3 轮问答与黄色选区对应，取消高亮可见。 |
| [MW-017](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-587) | ![确认稿 MW-017](pairs/MW-017-figma.png) | ![Windows MW-017](pairs/MW-017-actual.png) | PASS　能区分返回和仅导出文字。位置不明时不在原文上猜测。 |
| [MW-018](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=15-615) | ![确认稿 MW-018](pairs/MW-018-figma.png) | ![Windows MW-018](pairs/MW-018-actual.png) | PASS　3 处中匹配 2 处，跳过只影响标记。 |
| [MW-018C](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-2597) | ![确认稿 MW-018C](pairs/MW-018C-figma.png) | ![Windows MW-018C](pairs/MW-018C-actual.png) | PASS　保留 8 轮和 2 处高亮。按实际写盘结果显示文件名与保存状态。 |

## 使用与验证

按住 Ctrl 单击托盘图标，打开导出窗口。选中 Gemini 回答后再次用该入口可追加选区。通过“查看本次选区”查看记录，点击其他选区切换详情。关闭窗口会清除本次记录。文件格式可切换 PDF 和 Markdown，只有 PDF 保留高亮。选区缺少屏幕坐标时可以单独保存为文字。

导出前再次核对所读会话。示例中第 3 轮回答改写后出现两次相同文字。返回检查不写文件，选择跳过并导出后，两处原文都保留。PDFium 重开 2 页文件，读出 254 个非空白字符和 2 条标准高亮批注。批注正文“中文样本”和“混合文字”分别对应 1 组四边形，覆盖字符与选区一致。另测跨页、同文第二处和已存在文件保护。

MW-018C 沿用确认稿布局，原型的“导出示意”“模拟导出完成”“未创建真实文件”改为“导出完成”、实际文件名和“已保存到本地”。只有文件写入成功才进入该状态。

## 复审与验证边界

首轮目视通过后，第二位非作者在 MW-016、017、018 发现高亮与警告色差异。按 Figma 节点修正高亮底色 `#FFE07B`、文字 `#302907`、警告色 `#963E08`、分隔线 `#DADDE0` 和复选框描边 `#8894A4`，使用 Noto Sans SC 并保留系统字体回退。两位非作者复看重拍结果，均通过 5/5。余下细微差别是对勾形状、图标位置和部分文字基线。

原生选区使用本机合成回答控件的 Windows UI 自动化（UI Automation）文字接口。测试提供托盘修饰键、文件路径及失配条件，未访问真实 Gemini、日常浏览器或个人文件。真实客户端的进程名、角色标签、完整历史、分支和附件暴露情况待验证。未覆盖真实鼠标、系统保存框、混合缩放或第三方阅读器。静态复审未替代用户审图。
