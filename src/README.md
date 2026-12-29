# Mica for Windows · WPF 托盘应用

在 Windows x64 上用 .NET 10 SDK 构建。依赖和构建产物可放在独立目录。下面的 PowerShell 命令从仓库根目录执行，最后一条会输出 Velopack 安装程序路径。

```powershell
$env:MICA_OUT = 'D:\Builds\Mica-for-Windows\app'
dotnet test src/Mica.Displays.Tests/Mica.Displays.Tests.csproj -c Release -p:SelfContained=true -m:1 --disable-build-servers
dotnet publish src/Mica.App/Mica.App.csproj -c Release -r win-x64 --self-contained true -m:1 --disable-build-servers
.\packaging\Pack.ps1 -Artifacts $env:MICA_OUT
```

安装包内含运行时。当前版本未签名，安装到当前用户的 `%LOCALAPPDATA%\YuukiAS.Mica`。从开始菜单打开 **Mica for Windows**，点太阳图标展开面板。再次启动会请求已有实例打开面板。按 Esc、再次点击托盘图标或移开焦点可隐藏面板。面板获得焦点时可按 Alt+F4 退出。

托盘左右键沿用原型的面板入口。右键菜单等待定稿。已安装版可用下列命令开关登录自启。开关默认关闭，只操作当前用户 Run 下的 `YuukiAS.Mica`。在「设置 → 应用 → 已安装的应用」卸载时会关闭安装目录中的进程并删除启动项。

```powershell
$mica = "$env:LOCALAPPDATA\YuukiAS.Mica\current\Mica.App.exe"
& $mica --startup-on
# 需要关闭自启时执行
& $mica --startup-off
```

## 亮度

- 内屏读取 WMI 亮度并按硬件支持的档位写入。外屏按 DDC/CI VCP 0x10 的实际最大值换算。每次写入后回读，数字只使用设备返回值。外屏 DDC/CI 不可用或亮度不可读时隐藏滑块，悬停在说明上可查看原始原因。重新打开会重新枚举和读取。
- 设备按型号与唯一 EDID 序列号匹配，序列号缺失或重复时使用设备实例路径。不按主屏、行号或设备名称写入。无法唯一匹配的镜像输出禁用调节。没有唯一序列号时，跨端口移动后可能被识别为新设备。
- 联动默认关闭。开启时固定各屏当前亮度之比，调节时按该比例换算，超出范围时限制到 0–100%。起始值为零的源屏按相同百分点增量联动。取消联动保留当前值。拓扑或电源恢复事件会清空待写队列并解除联动。
- 至少有两块可调屏幕时才显示联动开关。
- 「识别屏幕」沿用 MW-004 的「即将推出」。点「调色」进入单屏调节。背光不可读时可点「使用软件调暗」，再调节软件亮度。硬件亮度仍从托盘滑块调节。

## 调色与预设

- 在「RGB 与 Gamma」中，点「RGB」切换到对比度，再点一次返回通道亮度。点「预览」试用当前参数，再点「结束预览」、取消或收起面板可还原预览前的曲线。正式应用后收起面板保留调色，点「关闭调色」或正常退出会恢复原始曲线。
- 「查看预设」打开当前方案。点名称框选择或输入名称，点各屏色温可返回编辑。按「保存并应用」后，方案存入 `%LOCALAPPDATA%\YuukiAS.Mica\colors.json`，同名方案会更新。按设备标识匹配，缺少原设备时不按屏幕序号替换。首次使用「图书馆日常」按内外屏填入参考参数，保存后绑定设备。应用不写硬件背光。若只成功一部分，可重试失败的屏幕或回退已成功的屏幕。
- 「开启调色锁定」进入复验页。锁定默认关闭，只在本次运行生效。后台每 8 秒及显示变化、缩放变化或唤醒时检测，编辑时暂停定时检查。未锁定时保留手动恢复选择。锁定后仅重写读数偏离的屏幕，不调整 Windows 缩放。
- 软件色温为近似值，基于首次读取的原始曲线合成。RGB 和 Gamma 参数来自当前会话，设备验证读取三个通道的整条曲线。镜像、设备无法唯一识别、无法取得原曲线或开启高级颜色时拒绝写入。驱动拒写或读数不符会尝试还原。原屏幕断开时保留会话内的恢复记录，请重新连接后再退出。强制终止进程无法保证还原。

[确认稿、桌面截图与实测边界](../docs/design/PAIRS_COLOR_20261229.md)

## 验收

默认测试用假设备检查身份、数值、联动和 WPF 控件。实屏读数检查需要从开始菜单启动已安装版，再在当前 PowerShell 进程设置 `$env:MICA_NATIVE_SHOTS` 为已有的空输出目录，运行上面的测试命令。测试会额外用正式后端在隐藏 WPF 面板读取本机设备，记录面板控件画面和系统托盘图标边界。测试完成后用 `Remove-Item Env:MICA_NATIVE_SHOTS` 取消该次会话的选项。

实屏检查没有写入路径调用，不涉及其他桌面内容。对照显示器菜单、拖动背光、热插拔和真实注销登录仍需在实机上逐项核验。

## 耳机回连

从托盘面板点击「耳机回连」。只有一个已配对耳机时直接显示该设备，多个时点设备名选择。点「仅连接本次」不会保存设备或启动定时器。音频可用后可启用自动回连。应用将所选设备的容器标识保存到 `%LOCALAPPDATA%\YuukiAS.Mica\headset.txt`。关闭时清空设置并取消待发操作，已经交给驱动的请求无法撤销。暂停时点左上角返回可关闭自动回连。

- 按 Windows 已配对经典蓝牙设备和音频渲染端点的容器标识匹配。只对唯一匹配的耳机发送 [KSPROPERTY_ONESHOT_RECONNECT](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect)。驱动受理后继续检查音频端点。当前输出另查系统默认多媒体端点。「切回扬声器」打开 Windows 声音设置，最终选择由用户完成。
- 已启用时，启动、解锁和唤醒会重新检查。锁屏、睡眠或闲置 5 分钟后暂停。手动断开以及原因不明的已连接到离线变化均在本次进程中暂停 15 分钟，可提前恢复。重试退避为 10、30、90、300 秒，上限 300 秒。时间沿用原型候选值，等待实机校准。
- Windows 后端无法直接读取另一台设备占用情况。只在本机已占有经典蓝牙链路时尝试补连音频。占用未知或已满时不发起连接。此时仍可用 Windows 原有蓝牙设置手动操作。应用不配对、不删除配对、不安装驱动。
- 运行 `dotnet test src/Mica.slnx -c Release -m:1 --disable-build-servers` 验证。设置 `MICA_HEADSET_SHOTS` 为已有空目录并在登录桌面运行同一测试可导出五幅模拟设备面板，见[成对图](../docs/design/PAIRS_HEADSET_20261229.md)。
