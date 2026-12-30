# Windows 局域网互传对照与复审

[MF-P2-R1 的 Windows 画框](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=14-2)在演示画布上并列发送方和接收方。实现图取自 Windows 交互桌面会话 1 中两个各 461 × 471 DIP 的 WPF 窗口。自动化调用正式按钮，分别渲染窗口内容后左右并排，未截取其他应用。左窗和右窗各有独立证书、端口、会话及文件路径。设备名称是样例，两端均在本机运行。

| 画框 | 确认稿 | 桌面窗口 | 非作者静态复审 |
| --- | --- | --- | --- |
| [MT-04](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-107) | ![确认稿 MT-04](pairs/MT-04-figma.png) | ![Windows MT-04](pairs/MT-04-impl.png) | PASS　选择接收设备并显示设备码，对端仍看不到文件。 |
| [MT-06](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-230) | ![确认稿 MT-06](pairs/MT-06-figma.png) | ![Windows MT-06](pairs/MT-06-impl.png) | PASS　设备列表为空，保留重新检测及打开接收。 |
| [MT-08](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-340) | ![确认稿 MT-08](pairs/MT-08-figma.png) | ![Windows MT-08](pairs/MT-08-impl.png) | PASS　两端同号，隐藏文件名，允许拒绝。 |
| [MT-14](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-616) | ![确认稿 MT-14](pairs/MT-14-figma.png) | ![Windows MT-14](pairs/MT-14-impl.png) | PASS　注入锁定事件时不显示文件名，查看入口禁用。 |
| [MT-17](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-808) | ![确认稿 MT-17](pairs/MT-17-figma.png) | ![Windows MT-17](pairs/MT-17-impl.png) | PASS　保留原件及新名称，覆盖入口不易发现。 |
| [MT-20](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-1055) | ![确认稿 MT-20](pairs/MT-20-figma.png) | ![Windows MT-20](pairs/MT-20-impl.png) | PASS　收发分别计量，取消可见，去掉演示按钮。 |
| [MT-24](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-1399) | ![确认稿 MT-24](pairs/MT-24-figma.png) | ![Windows MT-24](pairs/MT-24-impl.png) | PASS　接收端显示实际改名结果和目录。 |
| [MT-33](https://www.figma.com/design/Pf5goqt45rzBAGeXTEuGs3?node-id=16-1749) | ![确认稿 MT-33](pairs/MT-33-figma.png) | ![Windows MT-33](pairs/MT-33-impl.png) | PASS　收发方向分列，保留隐私差异与手动兼容检查。 |

## 复审范围

独立非作者先按使用场景检查，再逐对复核。首轮 04、08、20、24 通过。06 补回已有身份的设备码，14 增加锁定时禁用查看，17 还原底栏和接收位置反馈，33 恢复接收方的方向与底色。返修复验和最终截图复审均为 8/8。覆盖入口位于新名称行，悬停和辅助功能名称提示覆盖原名，可发现性仍弱。用户尚未审图。

演示画布的返回、切换方向、模拟完成、模拟异常与模拟断网不进入程序。设备码与核验号动态生成。发送和接收进度按各端真实读写计量。接收端的第二份文件显示实际名称。MT-14 通过注入锁定状态验证隐藏，解除后仍需点查看内容。未锁定实际桌面。

## 复验

使用 .NET 10 Windows x64，在仓库根目录设置独立的 `MICA_OUT`，运行 `dotnet test src/Mica.slnx -c Release -m:1 --disable-build-servers`。在交互桌面设置 `MICA_TRANSFER_SHOTS` 为已有空目录可重拍。设置 `MICA_TRANSFER_TRAY=1` 会短暂创建独立通知区域图标，注入 Shift 状态并调用正式左键命令，检查接收默认关闭。测试不启动第二个已安装版，也不调整系统设置。

- **REAL_NATIVE** 两个同进程独立实例只绑定 127.0.0.1。通过单播 UDP 交换发现报文，Kestrel 与 HttpClient 使用双向证书的真实 HTTPS，校验收发两端六位数。3 个合成文件分别为 8、14、26 MiB。逐件回读 SHA-256 一致，已有文件原样保留。另测覆盖、取消清理、反向发送、拒绝错误证书、拒收后不交换清单、同长度篡改返回 422。
- **SIMULATED_HOST** 文件及目录选择使用隔离合成路径，传输中在接收端限速取图。空间不足用超过磁盘容量的清单覆盖。未模拟真实外部设备。
- **REAL_GATE** 物理鼠标点击、系统选择框和覆盖确认、打开资源管理器目录、真实锁屏、跨网卡组播、防火墙环境、跨机及 macOS、Android、第三方 LocalSend 客户端互通。未注册资源管理器右键菜单。
