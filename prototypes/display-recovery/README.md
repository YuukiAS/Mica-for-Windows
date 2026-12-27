# 图书馆日常 · 双屏调色恢复

这是一个 Windows 原生交互样例。窗口中的显示器、原色、HDR、拔插、唤醒与缩放变化全部来自内存。**操作不会改动真实屏幕或系统设置。** 退出进程即结束本次演练，再次启动从初始样例开始。

## 运行

在 Windows 11 x64、PowerShell 7 和 .NET 10 SDK 上，从仓库根运行。默认构建目录为 `prototypes/display-recovery/artifacts/`。工作站使用独立的 `$env:MICA_OUT` 和整机锁。

```powershell
dotnet build prototypes/display-recovery/DisplayRecovery.slnx -c Release -m:1 --disable-build-servers
$root = if ($env:MICA_OUT) { $env:MICA_OUT } else { 'prototypes/display-recovery/artifacts' }
& "$root/bin/Mica.Displays.Preview/release/Mica.Displays.Preview.exe"
```

## 先试右屏的缩放变化

1. 点击「应用方案」。两屏变为「符合方案」，此时锁定仍关闭。
2. 开启「锁定调色」，点「交换显示编号」。两块屏幕的编号会互换，颜色仍然对应原设备，写入次数不增加。
3. 在右屏依次点「缩放至 225%」和「缩放至 250%」。样例同时模拟右屏色彩丢失。每次只增加一次写入，右屏保留新的缩放，左屏仍为 225%，亮度仍分别为 32% 和 58%。
4. 关掉「锁定调色」，再点任意一边的「模拟调色丢失」。这次保留偏离的颜色，重新锁定后才恢复。点「模拟唤醒」会让所有可调的样例屏幕丢失调色。

![缩放后只恢复右屏](evidence/repaired.png)

## 再试还原与异常

- **离线还原**。应用方案后拔出便携屏，点「关闭调色并还原」。右屏先恢复原色，左屏显示待还原。接回便携屏时只还原左屏。两屏原始伽马分别为 1.04、0.98，均不同于方案值 1.00。
- **HDR**。右屏为 HDR 时不允许应用新方案。应用后再切换到 HDR，右屏暂不调色。若此时关闭调色，只还原左屏，待右屏恢复 SDR 后补齐。
- **回读失败**。在没有活动方案时勾选「应用时模拟右屏回读异常」，再点「应用方案」。第二块屏幕回读的伽马会偏离目标。系统应停止锁定、回滚两屏，并重新核对各自的原色。

| 等待原设备 | 已确认回滚 |
| --- | --- |
| ![离线屏幕待还原](evidence/pending.png) | ![写入异常后回滚](evidence/rollback.png) |

## 自动检查

```powershell
dotnet "$root/bin/Mica.Displays.Tests/release/Mica.Displays.Tests.dll"
./prototypes/display-recovery/Verify.ps1
```

策略测试覆盖设备标识缺失、重复、不可读、不可写、替代设备、重连、HDR、编号变化、异常与恢复。验证脚本用 `--verify` 启动同一 WPF EXE，在隐藏窗口驱动控件，将三个状态的原生渲染图和 `result.txt` 输出到独立目录。没有桌面截屏。

## 数据与边界

`Core/Display.cs` 中的目标值对应 [TODO](../../TODO.md) 的 RGB 亮度 / 对比度和伽马。样例中 RGB 只表示界面参数，未换算为真实硬件曲线。硬件亮度和缩放不会传给写颜色的方法作为修改值。界面显示的次数只计恢复程序的模拟颜色写入，不计样例主动制造的变化。

应用前先检查两屏是否唯一、已连接、可写、可回读且使用 SDR。写入后再次确认同一设备和本次连接。还原未完成时不允许新方案覆盖快照。已确认还原的设备从队列移除，避免另一屏稍后接入时覆盖这期间的新改动。

真实设备的稳定标识、颜色曲线生成与回读能力、睡眠及缩放事件均待 ThinkPad E16 与 18 英寸便携屏实测。WPF-UI 4.3.0 用于本轮原生操作演练，最终框架选择不在本任务范围。
