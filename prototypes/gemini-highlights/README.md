# Gemini 会话高亮 · Windows 原生演练

在自有 WPF 窗口中选择合成回答，临时标记一段文字，再把对话存为 Markdown 或有文字层和标准高亮批注的 PDF。窗口不接管 Gemini，不访问账号、日常浏览器、剪贴板或真实历史。两组对话均为固定测试内容。

## 运行

使用 Windows 11 x64、PowerShell 7、.NET 10 SDK。打印需要 WebView2 Runtime。命令从仓库根目录运行，工作站使用独立的 `MICA_OUT` 和整机锁。省略变量时构建输出位于样例下的 `artifacts/`。

```powershell
dotnet build prototypes/gemini-highlights/Reader.csproj -c Release -m:1 --disable-build-servers
$root = if ($env:MICA_OUT) { $env:MICA_OUT } else { 'prototypes/gemini-highlights/artifacts' }
& "$root/bin/Reader/release/Mica.Reader.exe"
```

## 试一次完整流程

1. 进入「阅读笔记」，开启默认关闭的「临时高亮」。在第一条 Gemini 回答里选中第二个「先让眼睛适应黑暗。」，点「高亮选区」。第一处和下一条回答里的同一句仍应保持原样。
2. 缩窄窗口、滚出视口再滚回。标记会按当前行宽重新绘制。切到「长对话」可单独添加高亮，切回后能看到原来的标记。选区只能来自一条回答，空白、重叠和不完整字符不会添加。
3. 在第二条回答里，从行内公式选到 Python 返回语句。分别点「导出 Markdown」和「导出 PDF」，选择本地新文件。Markdown 保留原始标记语言，不携带高亮。PDF 中代码与表格采用等宽排版，公式保留 TeX 源码，链接显示为文本。附件不可读时保留缺失说明。导出覆盖当前对话的全部消息，包括视口外内容。
4. 点「撤销」可移除最后一次标记。要取消其他高亮，在该标记内选中一段文字，点「取消高亮」。保留第一条回答的标记，点「模拟重新生成」。第一条回答改变，之前的标记会隐藏。导出 PDF 时会提示无法匹配的数量，默认取消。明确同意后才会省略这些标记。关闭高亮会清除两个会话的所有标记，退出后不会还原。

| 仅标中第二处 | 同一处随换行拆开 |
| --- | --- |
| ![一处高亮](evidence/marked.png) | ![窄窗口换行](evidence/wrapped.png) |

![重新生成后隐藏无法确认的标记](evidence/stale.png)

## 演练导出范围

「阅读笔记」右上角的下拉框模拟同一会话的不同读取结果。「长对话」使用固定的完整分支。

| 情景 | 预期结果 |
| --- | --- |
| 完整 · 原分支 / 另一分支 | 两个分支各自保留高亮，保存的文件只含当前分支。 |
| 模拟缺轮 | 缺少第二条消息。两种格式均先提示缺失数量，选择继续后才保存三条已完成的消息。 |
| 回答生成中 | 不能给尚未完成的回答加高亮。只能选择保存先前三条已完成消息。 |
| 起止范围未知 | 停止导出，不打开保存对话框。 |

部分导出默认取消。明确选择继续时，文件开头会标出「部分导出」、原因和保留的消息数量。PDF 若还有无法定位的标记，会再次询问是否省略。关闭窗口会取消尚未写入磁盘的打印任务。

![缺少第二条消息时的部分导出提示](evidence/partial.png)

## 隔离验证

```powershell
./prototypes/gemini-highlights/Verify.ps1
```

脚本用 `--verify` 运行同一 EXE。隐藏窗口通过 WPF 的 TextBox 选区与 UI Automation 提供程序核对 `GetSelection`、`GetText` 和 `GetBoundingRectangles`。按钮和开关使用自动化接口，保存路径和失配选择由测试提供。离屏渲染使用 192 DPI，窗口内容宽度为 775 或 689 DIP。没有激活可见窗口或截取桌面。

- 在原回答中用选区之前的文本长度确定偏移，核对 WPF 本身的选区和原文。标记只存放在当前进程中，按会话、轮次和原文版本隔离。绘制使用本控件每一行的字符位置，背景层不拦截输入。
- WebView2 在临时目录下复用样例专属的配置目录，每次打印使用 InPrivate 控制器。页面来自内存响应，禁用页面脚本，其余请求均返回拒绝。未写入 HTML 文件，专属目录可能保留运行时缓存。PDFiumCore 将最终文字层与原文顺序核对，忽略排版空白。位置不确定时停止保存，不搜索第一个同文片段。逐页生成标准 `/Highlight` 与 `/QuadPoints`，跨页的一处标记会拆分为多条批注。
- 每次检查使用新目录，保留 `result.txt`、四张 WPF 图、`reading.md`、`reading.pdf`、`unmarked.pdf`、`long.pdf` 以及分支、部分导出、字符回读测试文件与批注页渲染图。短样例按 A4 尺寸打印，长样例用 6 × 8 英寸纸张检查跨页情况。长样例参照 [Mica Web 的公开合成会话](https://github.com/YuukiAS/Mica-for-Web/blob/main/docs/product/samples/0.1-export/conversation.md)，沿用 120 条正文和首尾标记，角色显示为「你」和「Gemini」。
- 阅读器适配、真实客户端 UIA、历史完整性及混合 DPI 仍须实测。分支边界、角色和完成状态来自合成输入。尚未接入外部客户端的历史证明、MathML 或真实附件读取。样例中的页码和行数可能随字体和 WebView2 版本变化。
