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
- 至少有两块可调屏幕时才显示联动开关。「识别屏幕」「调色」「使用软件调暗」「查看预设」目前只在底部提示「即将推出」，不会改变显示器设置。

## 验收

默认测试用假设备检查身份、数值、联动和 WPF 控件。实屏读数检查需要从开始菜单启动已安装版，再在当前 PowerShell 进程设置 `$env:MICA_NATIVE_SHOTS` 为已有的空输出目录，运行上面的测试命令。测试会额外用正式后端在隐藏 WPF 面板读取本机设备，记录面板控件画面和系统托盘图标边界。测试完成后用 `Remove-Item Env:MICA_NATIVE_SHOTS` 取消该次会话的选项。

实屏检查没有写入路径调用，不涉及其他桌面内容。对照显示器菜单、拖动背光、热插拔和真实注销登录仍需在实机上逐项核验。
