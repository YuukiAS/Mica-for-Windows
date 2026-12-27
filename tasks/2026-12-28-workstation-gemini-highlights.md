# Gemini 合成会话高亮和导出

CUHK Workstation 从 [TODO](../TODO.md) 自取，基线 `origin/main` 的 `b160b72`。分支 `work/workstation-gemini-highlights`。仅改 `prototypes/gemini-highlights/`、本任务和根目录 `STATE.md` 本机小节，不依赖其他 PR 或跨端契约。

## 范围与验收

- 用 C#、WPF-UI 原生控件与自有合成对话验证 TextPattern 选区、文字与位置。按会话、轮次、版本及原文区分同文不同处，验证滚动、换行、切换会话、重新生成、撤销和关闭时清除。
- 用户主动导出后，Markdown 保留源码，不保留标记。PDF 尝试通过 [PR #2](https://github.com/YuukiAS/Mica-for-Windows/pull/2) 定案的 WebView2 与 PDFiumCore 路线保留文字层及高亮，重开核对重复文本与跨行位置。无法匹配时明确报告，不自动猜测位置。仅输出自有合成样例到用户选择的本地新文件，测试文件留在隔离构建目录。
- 用户在场项包括真实 Gemini 客户端、账号和完整分支历史、外部 UIA 位置、真实复制及多屏缩放，以及 Edge、Acrobat、iPad 阅读器互验。不读取真实用户窗口、对话、剪贴板或账户，不修改系统设置。

## 交接

本端隔离原型及验证已完成，[PR #6](https://github.com/YuukiAS/Mica-for-Windows/pull/6) 首轮复审后已修订。整机锁内 Release 构建零警告零错误。隐藏 WPF 演练共 92 项通过，包含 Unicode 边界和失配策略、自动化选区、窗口换行、会话隔离及 PDF 重开逐字核对。单行和跨行分别读到 1、2 个有面积的位置矩形。A4 短样例 1 页、2 条批注，6 × 8 英寸长样例 19 页、3 条批注，其中最后一处跨页。

[操作、复现与四张模拟图](../prototypes/gemini-highlights/README.md) · [限制和后续验收](../STATE.md)。本轮未接入外部客户端、跨屏和真实设备，公式保留 TeX 源码。

## 首轮复审与完整性保护

- PDFium 进程级初始化与串行访问，统一 Unicode 验证，LF 和 CRLF 排版。通过 emoji、组合字符和大于 2 MB 的合成 HTML 传输测试。打印使用内存响应和专属复用目录，未引入新依赖。
- 保留失焦选区，允许取消指定高亮。关闭在途导出时不写文件、不刷新已关闭窗口。
- 切换合成分支后只导出所选分支。范围未知或角色、顺序异常时停止。缺轮时验证两种格式均可取消，明确同意后回读部分 PDF。回答生成中时回读已确认的部分 Markdown。文件中注明原因和已保留消息数。真实客户端的历史与分支完整性验证仍需用户在场。
